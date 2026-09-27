using AutoCast.Application.Abstractions;
using AutoCast.Application.Workflow;
using AutoCast.Domain.Common;
using AutoCast.Domain.Enums;
using AutoCast.Domain.Productions;
using AutoCast.Providers.Common;
using AutoCast.Providers.Image;
using AutoCast.Providers.Storage;
using Microsoft.Extensions.Logging;

namespace AutoCast.Application.Metadata;

/// <summary>
/// The <see cref="IWorkflowStepHandler"/> for <see cref="MetadataWorkflowStepKeys.GenerateThumbnails"/>
/// (TASK-META-01): builds a thumbnail prompt from the production's working title, script hook, and
/// the owning channel's visual identity/style guidance, calls the configured
/// <see cref="IThumbnailProvider"/>, creates a new <see cref="Thumbnail"/> version with one
/// <see cref="ThumbnailCandidate"/> per returned candidate key, uploads each candidate's image bytes
/// via <see cref="IAssetStorage"/>, and marks each candidate <c>Ready</c>/<c>Failed</c> accordingly.
/// </summary>
/// <remarks>
/// <para>
/// <b>Independent from publication metadata (FR-META-03).</b> Per <see cref="IThumbnailProvider"/>'s
/// own remarks, the thumbnail prompt is built from the production's <c>ContentIdea.Topic</c> (the
/// working title) and the current ready script's hook - never from a <c>PublicationMetadataArtifact</c>
/// title candidate, which may not exist yet when this job runs.
/// </para>
/// <para>
/// <b>Visual identity guidance.</b> <c>ChannelStrategy.StyleGuidance</c> is reused as the channel's
/// visual/brand identity guidance and <c>ChannelProfile.ThumbnailStyle</c> as the desired thumbnail
/// style: the domain model has no dedicated "visual identity" field, and these are the closest
/// existing channel-level fields describing how a channel's content should look and feel.
/// </para>
/// <para>
/// <b>Explicit failure on invalid provider output.</b> An empty candidate list, or any candidate with
/// empty content or a non-image content type, fails the whole step before any domain writes happen -
/// never a partially-persisted, silently-invalid thumbnail version.
/// </para>
/// <para>
/// <b>Versioning.</b> Every run creates a brand-new <see cref="Thumbnail"/> version (mirroring
/// <c>GenerateScriptJob</c>); a retry after a transient failure simply produces another version
/// rather than mutating a prior one, keeping every attempt's candidates auditable.
/// </para>
/// </remarks>
public sealed class GenerateThumbnailsJob(
    IWorkflowExecutionRepository workflowExecutionRepository,
    IChannelRepository channelRepository,
    IThumbnailProvider thumbnailProvider,
    IAssetStorage assetStorage,
    MetadataOptions options,
    TimeProvider timeProvider,
    ILogger<GenerateThumbnailsJob> logger) : IWorkflowStepHandler
{
    private static readonly TimeSpan CallTimeout = TimeSpan.FromSeconds(120);

    private readonly IWorkflowExecutionRepository _workflowExecutionRepository =
        workflowExecutionRepository ?? throw new ArgumentNullException(nameof(workflowExecutionRepository));

    private readonly IChannelRepository _channelRepository =
        channelRepository ?? throw new ArgumentNullException(nameof(channelRepository));

    private readonly IThumbnailProvider _thumbnailProvider =
        thumbnailProvider ?? throw new ArgumentNullException(nameof(thumbnailProvider));

    private readonly IAssetStorage _assetStorage = assetStorage ?? throw new ArgumentNullException(nameof(assetStorage));
    private readonly MetadataOptions _options = options ?? throw new ArgumentNullException(nameof(options));
    private readonly TimeProvider _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
    private readonly ILogger<GenerateThumbnailsJob> _logger = logger ?? throw new ArgumentNullException(nameof(logger));

    /// <inheritdoc />
    public string StepKey => MetadataWorkflowStepKeys.GenerateThumbnails;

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

        var script = production.Scripts
            .Where(candidate => candidate.Status == ScriptStatus.Ready)
            .OrderByDescending(candidate => candidate.VersionNumber)
            .FirstOrDefault();
        if (script is null)
        {
            return Failed(message.WorkflowStepId, "No ready script exists for this production yet.");
        }

        var prompt = BuildPrompt(production.ContentIdea.Topic, script.Hook, channel);
        var request = new ThumbnailGenerationRequest
        {
            Title = production.ContentIdea.Topic,
            ScriptHook = script.Hook,
            VisualIdentityGuidance = channel.Strategy.StyleGuidance,
            ThumbnailStyle = channel.Profile.ThumbnailStyle,
            CandidateCount = _options.ThumbnailCandidateCount
        };

        var callOptions = ProviderCallOptions.Create(CallTimeout, message.WorkflowStepId);
        var outcome = await _thumbnailProvider.GenerateThumbnailAsync(request, callOptions, cancellationToken).ConfigureAwait(false);
        if (!outcome.IsSuccess)
        {
            return ProviderOutcome<WorkflowStageEffectResult>.Failed(outcome.Failure!);
        }

        var result = outcome.Value!;
        if (result.Candidates.Count == 0)
        {
            return Failed(message.WorkflowStepId, "The thumbnail provider returned no candidates.");
        }

        if (result.Candidates.Any(candidate => candidate.Content.Length == 0 ||
                !candidate.ContentType.StartsWith("image/", StringComparison.OrdinalIgnoreCase)))
        {
            return Failed(message.WorkflowStepId, "The thumbnail provider returned an invalid candidate (empty content or non-image content type).");
        }

        var now = _timeProvider.GetUtcNow();
        Thumbnail thumbnail;
        try
        {
            thumbnail = production.AddThumbnail(prompt, now);
        }
        catch (DomainRuleViolationException ex)
        {
            return Failed(message.WorkflowStepId, $"The thumbnail version failed domain validation: {ex.Message}");
        }

        var nextAssetVersion = production.Assets
            .Where(asset => asset.Kind == ProductionAssetKind.Thumbnail)
            .Select(asset => asset.VersionNumber)
            .DefaultIfEmpty(0)
            .Max() + 1;

        var readyCount = 0;
        foreach (var candidateResult in result.Candidates)
        {
            var candidate = production.AddThumbnailCandidate(thumbnail.Id, prompt, now);
            var assetVersionNumber = nextAssetVersion++;
            var canonicalPath = ProductionAssetPathBuilder.Build(
                production.ChannelId, production.Id, ProductionAssetKind.Thumbnail, assetVersionNumber);

            using var content = new MemoryStream(candidateResult.Content, writable: false);
            var uploadOutcome = await _assetStorage.UploadAsync(
                new AssetUploadRequest { CanonicalPath = canonicalPath, Content = content, MediaType = candidateResult.ContentType },
                callOptions,
                cancellationToken).ConfigureAwait(false);

            if (!uploadOutcome.IsSuccess)
            {
                production.FailThumbnailCandidate(thumbnail.Id, candidate.Id, now);
                _logger.LogWarning(
                    "Failed to upload thumbnail candidate {CandidateKey} for production {ProductionId}: {Message}",
                    candidateResult.CandidateKey, production.Id, uploadOutcome.Failure!.Message);
                continue;
            }

            var upload = uploadOutcome.Value!;
            var asset = production.AddAsset(
                ProductionAssetKind.Thumbnail,
                canonicalPath,
                candidateResult.ContentType,
                upload.SizeBytes,
                upload.Sha256Checksum,
                message.WorkflowStepId,
                assetVersionNumber,
                replacesAssetId: null,
                sceneId: null,
                now);
            production.MarkThumbnailCandidateReady(thumbnail.Id, candidate.Id, asset.Id, now);
            readyCount++;
        }

        if (readyCount == 0)
        {
            return Failed(message.WorkflowStepId, "Every thumbnail candidate failed to upload; no candidate is ready for selection.");
        }

        _logger.LogInformation(
            "Persisted thumbnail version {VersionNumber} ({ThumbnailId}) for production {ProductionId} with {ReadyCount}/{TotalCount} ready candidates from provider {ProviderName} (prompt {PromptVersion}).",
            thumbnail.VersionNumber,
            thumbnail.Id,
            production.Id,
            readyCount,
            result.Candidates.Count,
            AzureOpenAiThumbnailProvider.ProviderName,
            AzureOpenAiThumbnailProvider.ThumbnailPromptVersion);

        return ProviderOutcome<WorkflowStageEffectResult>.Success(new WorkflowStageEffectResult(thumbnail.Id));
    }

    private static string BuildPrompt(string title, string scriptHook, Domain.Channels.Channel channel) =>
        $"Create a YouTube video thumbnail in the style '{channel.Profile.ThumbnailStyle}'. " +
        $"Video title: \"{title}\". Core promise/hook: \"{scriptHook}\". " +
        $"Channel visual identity guidance: {channel.Strategy.StyleGuidance}.";

    private static ProviderOutcome<WorkflowStageEffectResult> Failed(Guid correlationId, string message) =>
        ProviderOutcome<WorkflowStageEffectResult>.Failed(ProviderFailure.Create(
            ProviderFailureCategory.Validation,
            "GenerateThumbnailsJob",
            message,
            correlationId,
            DateTimeOffset.UtcNow));
}
