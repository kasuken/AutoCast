using AutoCast.Application.Abstractions;
using AutoCast.Application.Workflow;
using AutoCast.Domain.Common;
using AutoCast.Domain.Enums;
using AutoCast.Domain.Productions;
using AutoCast.Providers.Common;
using AutoCast.Providers.Storage;
using AutoCast.Providers.Video;
using Microsoft.Extensions.Logging;

namespace AutoCast.Application.Media;

/// <summary>
/// The <see cref="IWorkflowStepHandler"/> for <see cref="MediaWorkflowStepKeys.PollSceneRenders"/>
/// (TASK-MEDIA-05, TASK-MEDIA-06): for each scene with an in-flight remote render job, calls
/// <see cref="IVideoGenerator.GetStatusAsync"/> exactly once, applies DISC-07's stalled-render
/// timeout, and - on a <see cref="VideoGenerationStatus.Completed"/> result - uploads the returned
/// clip bytes to their canonical per-scene path and attaches them to the scene.
/// </summary>
/// <remarks>
/// <para>
/// <b>Never blocks.</b> This handler calls <c>GetStatusAsync</c> once per in-flight scene per
/// execution and never loops or sleeps waiting for completion. A <see cref="VideoGenerationStatus.Queued"/>/
/// <see cref="VideoGenerationStatus.Running"/> result simply means the scene is left as-is; if any
/// scene remains non-terminal after this pass, this handler returns a
/// <see cref="ProviderFailureCategory.Transient"/> failure purely to make the workflow's existing
/// retry/backoff mechanism (EPIC-WF) redispatch this same step later - never a
/// <see cref="System.Threading.Tasks.Task.Delay"/> or spin-wait.
/// </para>
/// <para>
/// <b>Stalled renders.</b> A scene submitted more than <see cref="MediaOptions.StalledRenderTimeout"/>
/// ago with no terminal status is marked failed with a "render timed out" reason without even
/// calling <c>GetStatusAsync</c> for it, per DISC-07.
/// </para>
/// <para>
/// <b>Clip download and validation (TASK-MEDIA-06).</b> <see cref="IVideoGenerator.GetStatusAsync"/>'s
/// own contract already returns the decoded clip bytes inline on completion (see
/// <c>RunPodVideoGenerator</c>'s remarks: RunPod's status response carries only a URL, and the
/// adapter downloads it before returning), so no separate "download" call is needed here - this
/// handler treats <see cref="VideoGenerationStatusResult.ClipContent"/> as already downloaded.
/// Zero-byte content, or a content type that does not look like a video, is never accepted as a
/// completed clip: the scene is instead marked failed (retry-eligible, up to DISC-07's attempt cap)
/// rather than silently treated as a success. A scene whose render is still pending, running, or has
/// failed does not affect any other scene's already-attached clip - partial progress is always
/// retained.
/// </para>
/// <para>
/// <b>Cost cap.</b> This handler only records each scene's terminal outcome; whether a failed
/// scene's attempt count has exhausted DISC-07's 3-attempt cap (and the render should therefore be
/// permanently failed rather than resubmitted) is decided by <c>SubmitSceneRendersJob</c> the next
/// time it runs, since resubmission - not polling - is where that decision has an effect.
/// </para>
/// </remarks>
public sealed class PollVideoStatusJob(
    IWorkflowExecutionRepository workflowExecutionRepository,
    IVideoGenerator videoGenerator,
    IAssetStorage assetStorage,
    MediaOptions options,
    TimeProvider timeProvider,
    ILogger<PollVideoStatusJob> logger) : IWorkflowStepHandler
{
    private static readonly TimeSpan CallTimeout = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan RescheduleDelay = TimeSpan.FromSeconds(20);

    private readonly IWorkflowExecutionRepository _workflowExecutionRepository =
        workflowExecutionRepository ?? throw new ArgumentNullException(nameof(workflowExecutionRepository));

    private readonly IVideoGenerator _videoGenerator = videoGenerator ?? throw new ArgumentNullException(nameof(videoGenerator));
    private readonly IAssetStorage _assetStorage = assetStorage ?? throw new ArgumentNullException(nameof(assetStorage));
    private readonly MediaOptions _options = options ?? throw new ArgumentNullException(nameof(options));
    private readonly TimeProvider _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
    private readonly ILogger<PollVideoStatusJob> _logger = logger ?? throw new ArgumentNullException(nameof(logger));

    /// <inheritdoc />
    public string StepKey => MediaWorkflowStepKeys.PollSceneRenders;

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

        var now = _timeProvider.GetUtcNow();
        var active = render.Scenes
            .Where(scene => scene.RemoteJobId is not null && scene.Status is SceneRenderStatus.Submitted or SceneRenderStatus.Running)
            .OrderBy(scene => scene.Order)
            .ToArray();

        var callOptions = ProviderCallOptions.Create(CallTimeout, message.WorkflowStepId);
        foreach (var scene in active)
        {
            if (now - scene.SubmittedAtUtc!.Value > _options.StalledRenderTimeout)
            {
                production.MarkSceneRenderFailed(
                    render.Id,
                    scene.Id,
                    $"Render timed out after exceeding the {_options.StalledRenderTimeout.TotalMinutes:0}-minute stalled-render threshold (DISC-07).",
                    now);
                _logger.LogWarning(
                    "Scene {SceneId} of production {ProductionId} timed out waiting on remote job {RemoteJobId}.",
                    scene.Id,
                    production.Id,
                    scene.RemoteJobId);
                continue;
            }

            var statusOutcome = await _videoGenerator.GetStatusAsync(scene.RemoteJobId!, callOptions, cancellationToken)
                .ConfigureAwait(false);
            if (!statusOutcome.IsSuccess)
            {
                _logger.LogWarning(
                    "Polling scene {SceneId} of production {ProductionId} failed ({Category}).",
                    scene.Id,
                    production.Id,
                    statusOutcome.Failure!.Category);
                return ProviderOutcome<WorkflowStageEffectResult>.Failed(statusOutcome.Failure!);
            }

            var status = statusOutcome.Value!;
            switch (status.Status)
            {
                case VideoGenerationStatus.Queued:
                    break;
                case VideoGenerationStatus.Running:
                    if (scene.Status != SceneRenderStatus.Running)
                    {
                        production.MarkSceneRenderRunning(render.Id, scene.Id, now);
                    }

                    break;
                case VideoGenerationStatus.Completed:
                    {
                        var attachOutcome = await AttachCompletedClipAsync(
                            production, render, scene, status, message.WorkflowStepId, callOptions, now, cancellationToken)
                            .ConfigureAwait(false);
                        if (attachOutcome is not null)
                        {
                            return attachOutcome;
                        }

                        break;
                    }

                case VideoGenerationStatus.Failed:
                    production.MarkSceneRenderFailed(
                        render.Id, scene.Id, status.FailureReason ?? "The render provider reported a failure.", now);
                    break;
                default:
                    return Failed(message.WorkflowStepId, $"Unrecognized render status '{status.Status}' for scene {scene.Id}.");
            }
        }

        var stillActive = render.Scenes.Count(scene => scene.Status is SceneRenderStatus.Submitted or SceneRenderStatus.Running);
        if (stillActive > 0)
        {
            return ProviderOutcome<WorkflowStageEffectResult>.Failed(ProviderFailure.Create(
                ProviderFailureCategory.Transient,
                "PollVideoStatusJob",
                $"{stillActive} scene(s) are still rendering; will poll again later.",
                message.WorkflowStepId,
                DateTimeOffset.UtcNow,
                RescheduleDelay));
        }

        return ProviderOutcome<WorkflowStageEffectResult>.Success(new WorkflowStageEffectResult(null));
    }

    private async Task<ProviderOutcome<WorkflowStageEffectResult>?> AttachCompletedClipAsync(
        Production production,
        VideoRender render,
        SceneBrief scene,
        VideoGenerationStatusResult status,
        Guid workflowStepId,
        ProviderCallOptions callOptions,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        if (status.ClipContent is not { Length: > 0 } clipContent ||
            string.IsNullOrWhiteSpace(status.ContentType) ||
            !status.ContentType.StartsWith("video/", StringComparison.OrdinalIgnoreCase))
        {
            production.MarkSceneRenderFailed(
                render.Id, scene.Id, "The render provider returned corrupt or empty clip content.", now);
            _logger.LogWarning(
                "Scene {SceneId} of production {ProductionId} completed with corrupt or empty content; marked failed.",
                scene.Id,
                production.Id);
            return null;
        }

        var canonicalPath = ProductionAssetPathBuilder.Build(
            production.ChannelId, production.Id, ProductionAssetKind.SceneClip, render.VersionNumber, scene.Id);

        using var content = new MemoryStream(clipContent, writable: false);
        var uploadOutcome = await _assetStorage.UploadAsync(
            new AssetUploadRequest { CanonicalPath = canonicalPath, Content = content, MediaType = status.ContentType },
            callOptions,
            cancellationToken).ConfigureAwait(false);
        if (!uploadOutcome.IsSuccess)
        {
            return ProviderOutcome<WorkflowStageEffectResult>.Failed(uploadOutcome.Failure!);
        }

        var upload = uploadOutcome.Value!;
        try
        {
            var asset = production.AddAsset(
                ProductionAssetKind.SceneClip,
                canonicalPath,
                status.ContentType,
                upload.SizeBytes,
                upload.Sha256Checksum,
                workflowStepId,
                render.VersionNumber,
                replacesAssetId: null,
                sceneId: scene.Id,
                now);
            production.AttachSceneClip(render.Id, scene.Id, asset.Id, now);
            production.MarkSceneRenderCompleted(render.Id, scene.Id, now);
        }
        catch (DomainRuleViolationException ex)
        {
            return Failed(workflowStepId, $"Recording the completed scene clip failed domain validation: {ex.Message}");
        }

        _logger.LogInformation(
            "Attached completed clip for scene {SceneId} of production {ProductionId} ({SizeBytes} bytes).",
            scene.Id,
            production.Id,
            upload.SizeBytes);
        return null;
    }

    private static ProviderOutcome<WorkflowStageEffectResult> Failed(Guid correlationId, string message) =>
        ProviderOutcome<WorkflowStageEffectResult>.Failed(ProviderFailure.Create(
            ProviderFailureCategory.Validation,
            "PollVideoStatusJob",
            message,
            correlationId,
            DateTimeOffset.UtcNow));
}
