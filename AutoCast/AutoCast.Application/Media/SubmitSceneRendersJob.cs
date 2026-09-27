using AutoCast.Application.Abstractions;
using AutoCast.Application.Workflow;
using AutoCast.Domain.Common;
using AutoCast.Domain.Enums;
using AutoCast.Domain.Productions;
using AutoCast.Providers.Common;
using AutoCast.Providers.Video;
using Microsoft.Extensions.Logging;

namespace AutoCast.Application.Media;

/// <summary>
/// The <see cref="IWorkflowStepHandler"/> for <see cref="MediaWorkflowStepKeys.SubmitSceneRenders"/>
/// (TASK-MEDIA-04): submits each of the current <see cref="VideoRender"/>'s not-yet-submitted scenes
/// to <see cref="IVideoGenerator.SubmitAsync"/> exactly once, bounded by DISC-07's
/// <see cref="MediaOptions.MaxConcurrentSceneSubmissionsPerProduction"/> concurrency cap.
/// </summary>
/// <remarks>
/// <para>
/// <b>Persist-then-schedule ordering.</b> Each scene's returned remote job id is committed to the
/// domain - and immediately flushed to the database via <see cref="IWorkflowExecutionRepository.SaveChangesAsync"/>
/// - before this handler moves on to the next scene, rather than batching every scene's write into
/// the single save <see cref="WorkflowStepExecutor"/> performs after this handler returns. This is a
/// deliberate, narrowly-scoped exception to the usual "handler never saves" convention: it bounds a
/// crash's "ambiguous submission" window to at most one in-flight scene rather than the whole batch,
/// so a retry after a crash can never resubmit a scene whose job id already made it to the database,
/// and only ever resubmits a scene whose submission never durably landed.
/// </para>
/// <para>
/// <b>Ambiguous submissions.</b> When <see cref="IVideoGenerator.SubmitAsync"/> itself fails (for
/// example, the HTTP call to <c>/run</c> timed out with no response), this handler never calls
/// <see cref="Production.SubmitSceneRender"/> for that scene - there is no job id to persist - and
/// returns the provider's own failure (typically <see cref="ProviderFailureCategory.Transient"/>,
/// therefore retryable) so the workflow's existing retry mechanism resubmits that same scene later.
/// </para>
/// <para>
/// <b>Concurrency cap and rescheduling.</b> At most <see cref="MediaOptions.MaxConcurrentSceneSubmissionsPerProduction"/>
/// scenes may be in flight (submitted or running) at once. When more eligible scenes remain after
/// this pass - either because the cap left them waiting for a slot, or a mid-batch failure stopped
/// the loop early - this handler returns a <see cref="ProviderFailureCategory.Transient"/> failure so
/// the workflow's existing retry/backoff mechanism (EPIC-WF) redispatches this same step later,
/// rather than blocking or spin-waiting for a slot to free.
/// </para>
/// <para>
/// <b>Cost cap.</b> If any scene has already exhausted DISC-07's <see cref="MediaOptions.MaxAttemptsPerScene"/>
/// render attempts, this handler fails permanently (non-retryable) without submitting anything
/// further, surfacing the exhausted scene to the operator instead of retrying indefinitely.
/// </para>
/// </remarks>
public sealed class SubmitSceneRendersJob(
    IWorkflowExecutionRepository workflowExecutionRepository,
    IVideoGenerator videoGenerator,
    MediaOptions options,
    TimeProvider timeProvider,
    ILogger<SubmitSceneRendersJob> logger) : IWorkflowStepHandler
{
    private static readonly TimeSpan CallTimeout = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan RescheduleDelay = TimeSpan.FromSeconds(15);

    private readonly IWorkflowExecutionRepository _workflowExecutionRepository =
        workflowExecutionRepository ?? throw new ArgumentNullException(nameof(workflowExecutionRepository));

    private readonly IVideoGenerator _videoGenerator = videoGenerator ?? throw new ArgumentNullException(nameof(videoGenerator));
    private readonly MediaOptions _options = options ?? throw new ArgumentNullException(nameof(options));
    private readonly TimeProvider _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
    private readonly ILogger<SubmitSceneRendersJob> _logger = logger ?? throw new ArgumentNullException(nameof(logger));

    /// <inheritdoc />
    public string StepKey => MediaWorkflowStepKeys.SubmitSceneRenders;

    /// <inheritdoc />
    public async Task<ProviderOutcome<WorkflowStageEffectResult>> RunAsync(
        WorkflowStepDispatchMessage message, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(message);

        var production = await _workflowExecutionRepository
            .FindByWorkflowExecutionIdAsync(message.WorkflowExecutionId, cancellationToken)
            .ConfigureAwait(false)
            ?? throw new WorkflowStepDispatchException(
                $"Workflow execution '{message.WorkflowExecutionId}' does not exist.", isPermanent: true);

        var render = production.VideoRenders.OrderByDescending(candidate => candidate.VersionNumber).FirstOrDefault();
        if (render is null)
        {
            return Failed(message.WorkflowStepId, "No scene briefs exist for this production yet.");
        }

        var exhausted = render.Scenes
            .Count(scene => scene.Status == SceneRenderStatus.Failed && scene.AttemptCount >= _options.MaxAttemptsPerScene);
        if (exhausted > 0)
        {
            return PermanentFailure(
                message.WorkflowStepId,
                $"{exhausted} scene(s) exhausted their {_options.MaxAttemptsPerScene}-attempt render cost cap (DISC-07).");
        }

        var inFlight = render.Scenes.Count(scene => scene.Status is SceneRenderStatus.Submitted or SceneRenderStatus.Running);
        var availableSlots = Math.Max(0, _options.MaxConcurrentSceneSubmissionsPerProduction - inFlight);

        var eligible = render.Scenes
            .Where(scene =>
                scene.Status == SceneRenderStatus.Pending ||
                (scene.Status == SceneRenderStatus.Failed && scene.AttemptCount < _options.MaxAttemptsPerScene))
            .OrderBy(scene => scene.Order)
            .ToArray();

        var toSubmit = eligible.Take(availableSlots).ToArray();
        var callOptions = ProviderCallOptions.Create(CallTimeout, message.WorkflowStepId);
        var now = _timeProvider.GetUtcNow();

        foreach (var scene in toSubmit)
        {
            var submission = await _videoGenerator.SubmitAsync(
                new VideoGenerationRequest { SceneId = scene.Id, Prompt = scene.Prompt, DurationSeconds = scene.DurationSeconds },
                callOptions,
                cancellationToken).ConfigureAwait(false);
            if (!submission.IsSuccess)
            {
                _logger.LogWarning(
                    "Submitting scene {SceneId} of production {ProductionId} failed ({Category}); no job id was persisted.",
                    scene.Id,
                    production.Id,
                    submission.Failure!.Category);
                return ProviderOutcome<WorkflowStageEffectResult>.Failed(submission.Failure!);
            }

            try
            {
                production.SubmitSceneRender(render.Id, scene.Id, submission.Value!.RemoteJobId, now);
            }
            catch (DomainRuleViolationException ex)
            {
                return Failed(message.WorkflowStepId, $"Recording scene submission failed domain validation: {ex.Message}");
            }

            // Persist-then-schedule (TASK-MEDIA-04): commit this scene's remote job id durably
            // before touching any other scene, so a crash immediately after this point can never
            // cause this scene to be resubmitted.
            await _workflowExecutionRepository.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

            _logger.LogInformation(
                "Submitted scene {SceneId} (order {Order}) of production {ProductionId} as remote job {RemoteJobId}.",
                scene.Id,
                scene.Order,
                production.Id,
                submission.Value.RemoteJobId);
        }

        var remaining = eligible.Length - toSubmit.Length;
        if (remaining > 0)
        {
            return ProviderOutcome<WorkflowStageEffectResult>.Failed(ProviderFailure.Create(
                ProviderFailureCategory.Transient,
                "SubmitSceneRendersJob",
                $"{remaining} scene(s) remain queued behind the {_options.MaxConcurrentSceneSubmissionsPerProduction}-submission concurrency cap; will resubmit once a slot frees.",
                message.WorkflowStepId,
                DateTimeOffset.UtcNow,
                RescheduleDelay));
        }

        return ProviderOutcome<WorkflowStageEffectResult>.Success(new WorkflowStageEffectResult(null));
    }

    private static ProviderOutcome<WorkflowStageEffectResult> Failed(Guid correlationId, string message) =>
        ProviderOutcome<WorkflowStageEffectResult>.Failed(ProviderFailure.Create(
            ProviderFailureCategory.Validation,
            "SubmitSceneRendersJob",
            message,
            correlationId,
            DateTimeOffset.UtcNow));

    private static ProviderOutcome<WorkflowStageEffectResult> PermanentFailure(Guid correlationId, string message) =>
        ProviderOutcome<WorkflowStageEffectResult>.Failed(ProviderFailure.Create(
            ProviderFailureCategory.Permanent,
            "SubmitSceneRendersJob",
            message,
            correlationId,
            DateTimeOffset.UtcNow));
}
