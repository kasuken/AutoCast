using AutoCast.Application.Abstractions;
using AutoCast.Application.Storage;
using AutoCast.Application.Workflow;
using AutoCast.Domain.Enums;
using AutoCast.Domain.Productions;
using AutoCast.Providers.Common;
using AutoCast.Providers.Storage;
using Microsoft.Extensions.Logging;

namespace AutoCast.Application.Metadata;

/// <summary>Default <see cref="IMetadataReviewService"/> implementation (TASK-META-07).</summary>
public sealed class MetadataReviewService(
    IWorkflowExecutionRepository workflowExecutionRepository,
    IChannelRepository channelRepository,
    IArtifactStorage artifactStorage,
    TimeProvider timeProvider,
    ILogger<MetadataReviewService> logger) : IMetadataReviewService
{
    private static readonly TimeSpan CallTimeout = TimeSpan.FromSeconds(30);

    private readonly IWorkflowExecutionRepository _workflowExecutionRepository =
        workflowExecutionRepository ?? throw new ArgumentNullException(nameof(workflowExecutionRepository));

    private readonly IChannelRepository _channelRepository =
        channelRepository ?? throw new ArgumentNullException(nameof(channelRepository));

    private readonly IArtifactStorage _artifactStorage = artifactStorage ?? throw new ArgumentNullException(nameof(artifactStorage));
    private readonly TimeProvider _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
    private readonly ILogger<MetadataReviewService> _logger = logger ?? throw new ArgumentNullException(nameof(logger));

    /// <inheritdoc />
    public async Task<MetadataReviewSnapshot> GetReviewAsync(Guid productionId, string actorUserId, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(actorUserId);

        var production = await _workflowExecutionRepository
            .FindByProductionIdAsync(productionId, cancellationToken)
            .ConfigureAwait(false);
        if (production is null)
        {
            throw new ProductionNotFoundException();
        }

        var channel = await _channelRepository.FindAsync(production.ChannelId, cancellationToken).ConfigureAwait(false);
        if (channel is null || !string.Equals(channel.OwnerUserId, actorUserId, StringComparison.Ordinal))
        {
            throw new ProductionNotFoundException();
        }

        var metadata = production.PublicationMetadataVersions.OrderByDescending(candidate => candidate.VersionNumber).FirstOrDefault();

        var readyScript = production.Scripts
            .Where(candidate => candidate.Status == ScriptStatus.Ready)
            .OrderByDescending(candidate => candidate.VersionNumber)
            .FirstOrDefault();
        var captionsAsset = readyScript is null
            ? null
            : production.Assets.SingleOrDefault(
                asset => asset.Kind == ProductionAssetKind.Captions && asset.VersionNumber == readyScript.VersionNumber);

        return new MetadataReviewSnapshot
        {
            ProductionId = production.Id,
            Metadata = metadata is null ? null : ToSnapshot(metadata),
            Captions = new CaptionsStatusSnapshot
            {
                Exists = captionsAsset is not null,
                ScriptVersionNumber = readyScript?.VersionNumber,
                DownloadUrl = captionsAsset is null ? null : DownloadUrl(production.Id, captionsAsset.Id)
            }
        };
    }

    /// <inheritdoc />
    public async Task<PublicationMetadataSnapshot> SelectTitleAsync(
        Guid productionId, Guid metadataId, Guid titleCandidateId, string actorUserId, CancellationToken cancellationToken)
    {
        var production = await LoadAuthorizedProductionAsync(productionId, actorUserId, cancellationToken).ConfigureAwait(false);
        var now = _timeProvider.GetUtcNow();
        production.SelectTitleCandidate(metadataId, titleCandidateId, now);
        await _workflowExecutionRepository.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        _logger.LogInformation(
            "User {ActorUserId} selected title candidate {TitleCandidateId} for metadata version {MetadataId} of production {ProductionId}.",
            actorUserId, titleCandidateId, metadataId, production.Id);

        return ToSnapshot(production.GetMetadata(metadataId));
    }

    /// <inheritdoc />
    public async Task<PublicationMetadataSnapshot> UpdateMetadataAsync(
        Guid productionId,
        Guid metadataId,
        string description,
        IReadOnlyList<string> tags,
        IReadOnlyList<string> hashtags,
        string shortDescription,
        string? socialPromotionText,
        string actorUserId,
        CancellationToken cancellationToken)
    {
        var production = await LoadAuthorizedProductionAsync(productionId, actorUserId, cancellationToken).ConfigureAwait(false);
        var current = production.GetMetadata(metadataId);
        var latest = production.PublicationMetadataVersions.OrderByDescending(candidate => candidate.VersionNumber).First();
        if (current.Id != latest.Id)
        {
            throw new InvalidOperationException("Only the most recent publication metadata version can be edited.");
        }

        var now = _timeProvider.GetUtcNow();
        var updated = production.AddPublicationMetadata(
            description,
            tags,
            hashtags,
            current.ThumbnailPrompt,
            current.PlaylistRecommendation,
            current.PinnedCommentDraft,
            shortDescription,
            socialPromotionText,
            now);

        // Carry forward the previous version's title candidates and selection (matched by title text,
        // since the new version assigns its own candidate identifiers) - editing description/tags is
        // not a request to re-run title generation. Chapters are deliberately not carried forward:
        // TASK-META-05's GenerateChaptersJob derives them afresh for this new version from the
        // production's current validated video duration, if/when it runs again.
        var previousSelectedTitle = current.TitleCandidates.SingleOrDefault(candidate => candidate.Id == current.SelectedTitleCandidateId);
        foreach (var titleCandidate in current.TitleCandidates)
        {
            var carried = production.AddTitleCandidate(updated.Id, titleCandidate.Title, titleCandidate.Style, now);
            if (previousSelectedTitle is not null && titleCandidate.Id == previousSelectedTitle.Id)
            {
                production.SelectTitleCandidate(updated.Id, carried.Id, now);
            }
        }

        production.MarkMetadataReady(updated.Id, now);

        // TASK-APPROVAL-03: this edit supersedes `current`. A pending or already-granted
        // Metadata-gate approval for that prior version must not be able to unblock this new one -
        // a safe no-op when no such approval exists.
        production.InvalidateApprovals(
            ApprovalGate.Metadata,
            current.VersionNumber,
            actorUserId,
            "Superseded by a manually edited metadata revision.",
            now);

        var canonicalArtifact = updated.ToArtifact();
        var canonicalPath = ProductionAssetPathBuilder.Build(
            production.ChannelId, production.Id, ProductionAssetKind.PublicationMetadata, updated.VersionNumber);
        var callOptions = ProviderCallOptions.Create(CallTimeout);
        var persistOutcome = await _artifactStorage.PersistAsync(canonicalPath, canonicalArtifact, callOptions, cancellationToken)
            .ConfigureAwait(false);
        if (!persistOutcome.IsSuccess)
        {
            throw new InvalidOperationException($"Persisting the edited metadata failed: {persistOutcome.Failure!.Message}");
        }

        var persisted = persistOutcome.Value!;
        production.AddAsset(
            ProductionAssetKind.PublicationMetadata,
            canonicalPath,
            "application/json",
            persisted.SizeBytes,
            persisted.Sha256Checksum,
            producingWorkflowStepId: null,
            updated.VersionNumber,
            replacesAssetId: null,
            sceneId: null,
            now);

        await _workflowExecutionRepository.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        _logger.LogInformation(
            "User {ActorUserId} edited publication metadata for production {ProductionId}, creating version {VersionNumber}.",
            actorUserId, production.Id, updated.VersionNumber);

        return ToSnapshot(updated);
    }

    private async Task<Production> LoadAuthorizedProductionAsync(Guid productionId, string actorUserId, CancellationToken cancellationToken)
    {
        var production = await _workflowExecutionRepository
            .FindByProductionIdAsync(productionId, cancellationToken)
            .ConfigureAwait(false);
        if (production is null)
        {
            throw new InvalidOperationException($"Production '{productionId}' does not exist.");
        }

        await ProductionOwnershipGuard.EnsureOwnerAsync(_channelRepository, production, actorUserId, cancellationToken)
            .ConfigureAwait(false);

        return production;
    }

    private static PublicationMetadataSnapshot ToSnapshot(PublicationMetadata metadata) => new()
    {
        MetadataId = metadata.Id,
        VersionNumber = metadata.VersionNumber,
        Description = metadata.Description,
        Tags = metadata.TagNames.ToArray(),
        Hashtags = metadata.HashtagNames.ToArray(),
        ThumbnailPrompt = metadata.ThumbnailPrompt,
        PlaylistRecommendation = metadata.PlaylistRecommendation,
        PinnedCommentDraft = metadata.PinnedCommentDraft,
        ShortDescription = metadata.ShortDescription ?? string.Empty,
        SocialPromotionText = metadata.SocialPromotionText,
        TitleCandidates = metadata.TitleCandidates
            .Select(candidate => new TitleCandidateSnapshot
            {
                Id = candidate.Id,
                Title = candidate.Title,
                Style = candidate.Style,
                IsSelected = candidate.Id == metadata.SelectedTitleCandidateId
            })
            .ToArray(),
        Chapters = metadata.Chapters
            .OrderBy(chapter => chapter.Order)
            .Select(chapter => new ChapterSnapshot { Order = chapter.Order, StartSeconds = chapter.StartSeconds, Title = chapter.Title })
            .ToArray()
    };

    private static string DownloadUrl(Guid productionId, Guid assetId) => $"/api/assets/{productionId}/{assetId}/download";
}
