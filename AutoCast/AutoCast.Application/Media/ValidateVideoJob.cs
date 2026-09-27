using AutoCast.Application.Abstractions;
using AutoCast.Application.Workflow;
using AutoCast.Domain.Common;
using AutoCast.Domain.Enums;
using AutoCast.Domain.Productions;
using AutoCast.Providers.Assembly;
using AutoCast.Providers.Common;
using Microsoft.Extensions.Logging;

namespace AutoCast.Application.Media;

/// <summary>
/// The <see cref="IWorkflowStepHandler"/> for <see cref="MediaWorkflowStepKeys.ValidateVideo"/>
/// (TASK-MEDIA-09): validates the current <see cref="VideoRender"/>'s assembled candidate video
/// against DISC-02's final-video thresholds, persisting typed findings on the render regardless of
/// outcome.
/// </summary>
/// <remarks>
/// <para>
/// <b>Duration tolerance (DISC-02).</b> The expected duration is the script's narration word count
/// divided by <see cref="MediaOptions.NarrationWordsPerSecond"/> (the same 2.5 words/second pace
/// DISC-02 defines for script duration estimation); the assembled video's actual duration must fall
/// within <see cref="MediaOptions.FinalVideoDurationTolerance"/> (+/-10%) of that expected duration.
/// This handler evaluates that tolerance itself from <see cref="VideoValidationResult.ActualDuration"/>
/// rather than relying solely on <see cref="VideoValidationResult.IsValid"/>, so the specific
/// "duration out of tolerance" finding is always recorded when it applies.
/// </para>
/// <para>
/// <b>Per-scene clip integrity.</b> Verifying that every expected per-scene clip is present,
/// non-zero-byte, and individually decodable is <see cref="IVideoValidationProvider"/>'s own
/// responsibility (it alone can inspect the assembled container); any such failure it reports comes
/// back as one of <see cref="VideoValidationResult.Findings"/> and is persisted here as a
/// <see cref="VideoValidationFindingKind.Other"/> finding.
/// </para>
/// <para>
/// <b>Never advances the production on failure.</b> This handler never calls
/// <see cref="Production.AdvanceState"/> itself (state advancement to
/// <see cref="Domain.Enums.ProductionState.VideoReady"/> is decided by the workflow orchestration
/// that dispatches the next stage using this step's completion as provenance, consistent with every
/// other EPIC-CONTENT/EPIC-MEDIA stage handler). Returning a failed outcome here is what actually
/// keeps the production from advancing: <c>WorkflowStepExecutor</c> fails the step (and therefore
/// the production) rather than completing it, and this handler never deletes or replaces the
/// render's clips or output asset either way.
/// </para>
/// </remarks>
public sealed class ValidateVideoJob(
    IWorkflowExecutionRepository workflowExecutionRepository,
    IChannelRepository channelRepository,
    IVideoValidationProvider videoValidationProvider,
    IApprovalGateEvaluator approvalGateEvaluator,
    MediaOptions options,
    TimeProvider timeProvider,
    ILogger<ValidateVideoJob> logger) : IWorkflowStepHandler
{
    private static readonly TimeSpan CallTimeout = TimeSpan.FromMinutes(5);

    private readonly IWorkflowExecutionRepository _workflowExecutionRepository =
        workflowExecutionRepository ?? throw new ArgumentNullException(nameof(workflowExecutionRepository));

    private readonly IChannelRepository _channelRepository =
        channelRepository ?? throw new ArgumentNullException(nameof(channelRepository));

    private readonly IVideoValidationProvider _videoValidationProvider =
        videoValidationProvider ?? throw new ArgumentNullException(nameof(videoValidationProvider));

    private readonly IApprovalGateEvaluator _approvalGateEvaluator =
        approvalGateEvaluator ?? throw new ArgumentNullException(nameof(approvalGateEvaluator));

    private readonly MediaOptions _options = options ?? throw new ArgumentNullException(nameof(options));
    private readonly TimeProvider _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
    private readonly ILogger<ValidateVideoJob> _logger = logger ?? throw new ArgumentNullException(nameof(logger));

    /// <inheritdoc />
    public string StepKey => MediaWorkflowStepKeys.ValidateVideo;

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

        var channel = await _channelRepository.FindAsync(production.ChannelId, cancellationToken).ConfigureAwait(false)
            ?? throw new WorkflowStepDispatchException(
                $"Channel '{production.ChannelId}' owning production '{production.Id}' does not exist.", isPermanent: true);

        var render = production.VideoRenders.OrderByDescending(candidate => candidate.VersionNumber).FirstOrDefault();
        if (render is null || render.OutputAssetId is null)
        {
            return Failed(message.WorkflowStepId, "No assembled candidate video exists for this production yet.");
        }

        var finalVideoAsset = production.GetAsset(render.OutputAssetId.Value);
        var script = production.GetScript(render.Scenes.First().ScriptId);
        var expectedDurationSeconds = EstimateNarrationDurationSeconds(script);

        var request = new VideoValidationRequest
        {
            VersionNumber = render.VersionNumber,
            VideoAssetUri = ToUri(finalVideoAsset.Uri),
            ExpectedDurationSeconds = expectedDurationSeconds,
            ExpectedSceneCount = render.Scenes.Count
        };

        var callOptions = ProviderCallOptions.Create(CallTimeout, message.WorkflowStepId);
        var validationOutcome = await _videoValidationProvider.ValidateAsync(request, callOptions, cancellationToken)
            .ConfigureAwait(false);
        if (!validationOutcome.IsSuccess)
        {
            return ProviderOutcome<WorkflowStageEffectResult>.Failed(validationOutcome.Failure!);
        }

        var result = validationOutcome.Value!;
        var findings = new List<VideoValidationFindingDraft>();
        var isValid = result.IsValid;

        if (result.ActualDuration is { } actualDuration)
        {
            var lowerBound = expectedDurationSeconds * (1 - _options.FinalVideoDurationTolerance);
            var upperBound = expectedDurationSeconds * (1 + _options.FinalVideoDurationTolerance);
            if ((double)actualDuration.TotalSeconds < (double)lowerBound || (double)actualDuration.TotalSeconds > (double)upperBound)
            {
                isValid = false;
                findings.Add(new VideoValidationFindingDraft(
                    VideoValidationFindingKind.DurationOutOfTolerance,
                    $"Actual duration {actualDuration.TotalSeconds:0}s is outside the +/-{_options.FinalVideoDurationTolerance:P0} tolerance of the expected {expectedDurationSeconds}s.",
                    null));
            }
        }

        if (result.HasAudio == false)
        {
            isValid = false;
            findings.Add(new VideoValidationFindingDraft(
                VideoValidationFindingKind.NoAudio, "The assembled video has no audio track.", null));
        }

        findings.AddRange(result.Findings.Select(
            message => new VideoValidationFindingDraft(VideoValidationFindingKind.Other, message, null)));

        var now = _timeProvider.GetUtcNow();
        var actualDurationSeconds = result.ActualDuration is { } duration
            ? (int)Math.Round(duration.TotalSeconds, MidpointRounding.AwayFromZero)
            : (int?)null;
        try
        {
            production.RecordVideoValidation(render.Id, isValid, findings, now, actualDurationSeconds);
        }
        catch (DomainRuleViolationException ex)
        {
            return Failed(message.WorkflowStepId, $"Recording the validation outcome failed domain validation: {ex.Message}");
        }

        if (!isValid)
        {
            _logger.LogWarning(
                "Final-video validation failed for render version {VersionNumber} of production {ProductionId}: {FindingCount} finding(s).",
                render.VersionNumber,
                production.Id,
                findings.Count);
            return Failed(
                message.WorkflowStepId,
                $"Final-video validation failed with {findings.Count} finding(s): {string.Join(" | ", findings.Select(f => f.Message))}");
        }

        _logger.LogInformation(
            "Final-video validation passed for render version {VersionNumber} of production {ProductionId}.",
            render.VersionNumber,
            production.Id);

        // TASK-APPROVAL-01: the Video gate is evaluated right where the render is decided valid,
        // before this step's completion lets the (future) orchestration move on to metadata
        // generation. In Full Auto, or with the Video gate off in Review Mode, this is a no-op and
        // the stage proceeds exactly as it always has.
        var pausedForApproval = StageApprovalGate.RequestIfRequired(
            _approvalGateEvaluator,
            production,
            channel.Profile,
            message.WorkflowExecutionId,
            message.WorkflowStepId,
            ApprovalGate.Video,
            render.VersionNumber,
            channel.OwnerUserId,
            now);

        return ProviderOutcome<WorkflowStageEffectResult>.Success(
            new WorkflowStageEffectResult(finalVideoAsset.Id, PausedForApproval: pausedForApproval));
    }

    private int EstimateNarrationDurationSeconds(Script script)
    {
        var wordCount = CountWords(script.Hook) + CountWords(script.Intro) +
            script.Sections.Sum(section => CountWords(section.Narration)) +
            CountWords(script.Conclusion) + CountWords(script.CallToAction);
        var seconds = wordCount / _options.NarrationWordsPerSecond;
        return (int)Math.Ceiling(seconds);
    }

    private static int CountWords(string text) =>
        text.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Length;

    private static Uri ToUri(string canonicalPathOrAbsoluteUrl) =>
        Uri.TryCreate(canonicalPathOrAbsoluteUrl, UriKind.Absolute, out var absolute)
            ? absolute
            : new Uri(canonicalPathOrAbsoluteUrl, UriKind.Relative);

    private static ProviderOutcome<WorkflowStageEffectResult> Failed(Guid correlationId, string message) =>
        ProviderOutcome<WorkflowStageEffectResult>.Failed(ProviderFailure.Create(
            ProviderFailureCategory.Validation,
            "ValidateVideoJob",
            message,
            correlationId,
            DateTimeOffset.UtcNow));
}
