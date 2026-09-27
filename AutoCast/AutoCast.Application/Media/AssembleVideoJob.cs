using AutoCast.Application.Abstractions;
using AutoCast.Application.Workflow;
using AutoCast.Domain.Common;
using AutoCast.Domain.Enums;
using AutoCast.Domain.Productions;
using AutoCast.Providers.Assembly;
using AutoCast.Providers.Common;
using AutoCast.Providers.Storage;
using Microsoft.Extensions.Logging;

namespace AutoCast.Application.Media;

/// <summary>
/// The <see cref="IWorkflowStepHandler"/> for <see cref="MediaWorkflowStepKeys.AssembleVideo"/>
/// (TASK-MEDIA-08): gathers the current <see cref="VideoRender"/>'s completed scene clips (in
/// order), its narration asset, and any already-existing captions asset, calls
/// <see cref="IVideoAssemblyProvider.AssembleAsync"/>, uploads the resulting candidate video to its
/// canonical path, and records it as the render's output.
/// </summary>
/// <remarks>
/// <para>
/// <b>Hands off to validation.</b> This handler calls <see cref="Production.CompleteVideoRender"/>
/// (which requires every scene's clip already attached, per <see cref="VideoRender.MarkCompleted"/>)
/// to record the assembled video as the render's own output - but it never itself advances
/// <see cref="Production.State"/> to <see cref="ProductionState.VideoReady"/>. That advance is
/// <c>ValidateVideoJob</c>'s (TASK-MEDIA-09) responsibility, once the candidate video has actually
/// passed validation; producing a candidate is not the same as declaring the video ready.
/// </para>
/// <para>
/// <b>Explicit failure on incomplete inputs.</b> If any scene's clip is not yet attached, or the
/// script's narration asset does not exist, this handler fails explicitly rather than assembling a
/// partial video - assembling with a missing scene silently would produce a broken final video with
/// no diagnostic trail.
/// </para>
/// <para>
/// <b>Captions.</b> A captions asset (TASK-META-06, a different not-yet-implemented epic) is passed
/// through when one already exists for this production; otherwise <see langword="null"/>, which
/// <see cref="FfmpegVideoAssemblyProvider"/> already handles correctly.
/// </para>
/// <para>
/// <b>Idempotency.</b> Before calling the assembly provider at all, this handler checks whether a
/// <see cref="ProductionAssetKind.FinalVideo"/> asset already exists for the current render version;
/// if so, it reconciles the render's completion (if not already recorded) and returns without
/// reassembling. A retry that did call the provider again would still be checksum-idempotent at the
/// <see cref="IAssetStorage"/> layer (TASK-STORAGE-03).
/// </para>
/// </remarks>
public sealed class AssembleVideoJob(
    IWorkflowExecutionRepository workflowExecutionRepository,
    IVideoAssemblyProvider videoAssemblyProvider,
    IAssetStorage assetStorage,
    TimeProvider timeProvider,
    ILogger<AssembleVideoJob> logger) : IWorkflowStepHandler
{
    private static readonly TimeSpan CallTimeout = TimeSpan.FromMinutes(15);

    private readonly IWorkflowExecutionRepository _workflowExecutionRepository =
        workflowExecutionRepository ?? throw new ArgumentNullException(nameof(workflowExecutionRepository));

    private readonly IVideoAssemblyProvider _videoAssemblyProvider =
        videoAssemblyProvider ?? throw new ArgumentNullException(nameof(videoAssemblyProvider));

    private readonly IAssetStorage _assetStorage = assetStorage ?? throw new ArgumentNullException(nameof(assetStorage));
    private readonly TimeProvider _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
    private readonly ILogger<AssembleVideoJob> _logger = logger ?? throw new ArgumentNullException(nameof(logger));

    /// <inheritdoc />
    public string StepKey => MediaWorkflowStepKeys.AssembleVideo;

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
        var existingFinalVideo = production.Assets.SingleOrDefault(
            asset => asset.Kind == ProductionAssetKind.FinalVideo && asset.VersionNumber == render.VersionNumber);
        if (existingFinalVideo is not null)
        {
            if (render.Status != VideoRenderStatus.Completed)
            {
                production.CompleteVideoRender(render.Id, existingFinalVideo.Id, now);
            }

            _logger.LogInformation(
                "Assembled video for render version {VersionNumber} of production {ProductionId} already exists; skipping assembly.",
                render.VersionNumber,
                production.Id);
            return ProviderOutcome<WorkflowStageEffectResult>.Success(new WorkflowStageEffectResult(existingFinalVideo.Id));
        }

        var scenes = render.Scenes.OrderBy(scene => scene.Order).ToArray();
        if (scenes.Length == 0 || scenes.Any(scene => scene.ClipAssetId is null))
        {
            return Failed(message.WorkflowStepId, "Not every scene has a completed clip yet; refusing to assemble a partial video.");
        }

        var scriptVersionNumber = production.GetScript(scenes[0].ScriptId).VersionNumber;
        var narrationAsset = production.Assets.SingleOrDefault(
            asset => asset.Kind == ProductionAssetKind.Narration && asset.VersionNumber == scriptVersionNumber);
        if (narrationAsset is null)
        {
            return Failed(message.WorkflowStepId, "The narration asset for this script version does not exist yet.");
        }

        var captionsAsset = production.Assets
            .Where(asset => asset.Kind == ProductionAssetKind.Captions)
            .OrderByDescending(asset => asset.VersionNumber)
            .FirstOrDefault();

        var clips = scenes
            .Select(scene => new VideoAssemblyClipInput
            {
                SceneId = scene.Id,
                Order = scene.Order,
                ClipAssetUri = ToUri(production.GetAsset(scene.ClipAssetId!.Value).Uri),
                DurationSeconds = scene.DurationSeconds
            })
            .ToArray();

        var request = new VideoAssemblyRequest
        {
            VersionNumber = render.VersionNumber,
            Clips = clips,
            NarrationAssetUri = ToUri(narrationAsset.Uri),
            CaptionsAssetUri = captionsAsset is null ? null : ToUri(captionsAsset.Uri)
        };

        var options = ProviderCallOptions.Create(CallTimeout, message.WorkflowStepId);
        var assemblyOutcome = await _videoAssemblyProvider.AssembleAsync(request, options, cancellationToken).ConfigureAwait(false);
        if (!assemblyOutcome.IsSuccess)
        {
            return ProviderOutcome<WorkflowStageEffectResult>.Failed(assemblyOutcome.Failure!);
        }

        var assembled = assemblyOutcome.Value!;
        var canonicalPath = ProductionAssetPathBuilder.Build(
            production.ChannelId, production.Id, ProductionAssetKind.FinalVideo, render.VersionNumber);

        using var content = new MemoryStream(assembled.VideoContent, writable: false);
        var uploadOutcome = await _assetStorage.UploadAsync(
            new AssetUploadRequest { CanonicalPath = canonicalPath, Content = content, MediaType = assembled.ContentType },
            options,
            cancellationToken).ConfigureAwait(false);
        if (!uploadOutcome.IsSuccess)
        {
            return ProviderOutcome<WorkflowStageEffectResult>.Failed(uploadOutcome.Failure!);
        }

        var upload = uploadOutcome.Value!;
        ProductionAsset finalVideoAsset;
        try
        {
            finalVideoAsset = production.AddAsset(
                ProductionAssetKind.FinalVideo,
                canonicalPath,
                assembled.ContentType,
                upload.SizeBytes,
                upload.Sha256Checksum,
                message.WorkflowStepId,
                render.VersionNumber,
                replacesAssetId: null,
                sceneId: null,
                now);
            production.CompleteVideoRender(render.Id, finalVideoAsset.Id, now);
        }
        catch (DomainRuleViolationException ex)
        {
            return Failed(message.WorkflowStepId, $"Recording the assembled video failed domain validation: {ex.Message}");
        }

        _logger.LogInformation(
            "Assembled candidate video for render version {VersionNumber} of production {ProductionId} ({SizeBytes} bytes, {SceneCount} scenes).",
            render.VersionNumber,
            production.Id,
            upload.SizeBytes,
            scenes.Length);

        return ProviderOutcome<WorkflowStageEffectResult>.Success(new WorkflowStageEffectResult(finalVideoAsset.Id));
    }

    private static Uri ToUri(string canonicalPathOrAbsoluteUrl) =>
        Uri.TryCreate(canonicalPathOrAbsoluteUrl, UriKind.Absolute, out var absolute)
            ? absolute
            : new Uri(canonicalPathOrAbsoluteUrl, UriKind.Relative);

    private static ProviderOutcome<WorkflowStageEffectResult> Failed(Guid correlationId, string message) =>
        ProviderOutcome<WorkflowStageEffectResult>.Failed(ProviderFailure.Create(
            ProviderFailureCategory.Validation,
            "AssembleVideoJob",
            message,
            correlationId,
            DateTimeOffset.UtcNow));
}
