using AutoCast.Application.Abstractions;
using AutoCast.Application.Workflow;
using AutoCast.Domain.Enums;
using AutoCast.Domain.Productions;
using AutoCast.Providers.Common;
using AutoCast.Providers.Storage;
using Microsoft.Extensions.Logging;

namespace AutoCast.Application.Metadata;

/// <summary>Default <see cref="IThumbnailSelectionService"/> implementation (TASK-META-02).</summary>
/// <remarks>
/// <see cref="RegenerateThumbnailsAsync"/> re-invokes <c>GenerateThumbnailsJob</c> directly (found by
/// its <see cref="IWorkflowStepHandler.StepKey"/> among the registered handlers) against the
/// production's existing <c>GenerateThumbnails</c> workflow step, rather than duplicating its
/// provider-calling and persistence logic here. This bypasses <c>WorkflowStepExecutor</c> (this is an
/// operator-initiated, out-of-band regeneration, not an automated pipeline attempt), so this service
/// - not the job - is responsible for persisting the result via <see cref="IWorkflowExecutionRepository.SaveChangesAsync"/>.
/// </remarks>
public sealed class ThumbnailSelectionService(
    IWorkflowExecutionRepository workflowExecutionRepository,
    IChannelRepository channelRepository,
    IAssetStorage assetStorage,
    IEnumerable<IWorkflowStepHandler> stepHandlers,
    TimeProvider timeProvider,
    ILogger<ThumbnailSelectionService> logger) : IThumbnailSelectionService
{
    private static readonly TimeSpan CallTimeout = TimeSpan.FromSeconds(30);

    private readonly IWorkflowExecutionRepository _workflowExecutionRepository =
        workflowExecutionRepository ?? throw new ArgumentNullException(nameof(workflowExecutionRepository));

    private readonly IChannelRepository _channelRepository =
        channelRepository ?? throw new ArgumentNullException(nameof(channelRepository));

    private readonly IAssetStorage _assetStorage = assetStorage ?? throw new ArgumentNullException(nameof(assetStorage));
    private readonly IReadOnlyList<IWorkflowStepHandler> _stepHandlers = stepHandlers?.ToArray() ?? throw new ArgumentNullException(nameof(stepHandlers));
    private readonly TimeProvider _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
    private readonly ILogger<ThumbnailSelectionService> _logger = logger ?? throw new ArgumentNullException(nameof(logger));

    /// <inheritdoc />
    public async Task<ThumbnailVersionSnapshot?> GetLatestThumbnailAsync(
        Guid productionId, string actorUserId, CancellationToken cancellationToken)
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

        var thumbnail = production.Thumbnails.OrderByDescending(candidate => candidate.VersionNumber).FirstOrDefault();
        return thumbnail is null ? null : ToSnapshot(thumbnail, production);
    }

    /// <inheritdoc />
    public async Task<ThumbnailVersionSnapshot> SelectCandidateAsync(
        Guid productionId, Guid thumbnailId, Guid candidateId, string actorUserId, CancellationToken cancellationToken)
    {
        var production = await LoadAuthorizedProductionAsync(productionId, actorUserId, cancellationToken).ConfigureAwait(false);
        var thumbnail = production.GetThumbnail(thumbnailId);
        var candidate = thumbnail.Candidates.SingleOrDefault(entry => entry.Id == candidateId)
            ?? throw new Domain.Common.DomainRuleViolationException("The thumbnail candidate does not belong to this thumbnail.");

        if (candidate.Status == ThumbnailCandidateStatus.Ready && candidate.AssetId is { } assetId)
        {
            var asset = production.GetAsset(assetId);
            var callOptions = ProviderCallOptions.Create(CallTimeout);
            var metadataOutcome = await _assetStorage.GetMetadataAsync(asset.Uri, callOptions, cancellationToken).ConfigureAwait(false);
            if (!metadataOutcome.IsSuccess)
            {
                throw new ThumbnailCandidateUnavailableException(
                    $"The candidate's image asset could not be verified in storage: {metadataOutcome.Failure!.Message}");
            }

            var metadata = metadataOutcome.Value!;
            if (!metadata.Exists)
            {
                throw new ThumbnailCandidateUnavailableException("The candidate's image asset no longer exists in storage.");
            }

            if (!string.Equals(metadata.Sha256Checksum, asset.Sha256Checksum, StringComparison.OrdinalIgnoreCase))
            {
                throw new ThumbnailCandidateUnavailableException(
                    "The candidate's stored image checksum no longer matches the recorded asset; it cannot be safely selected.");
            }
        }

        var now = _timeProvider.GetUtcNow();
        production.SelectThumbnailCandidate(thumbnailId, candidateId, now);
        await _workflowExecutionRepository.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        _logger.LogInformation(
            "User {ActorUserId} selected thumbnail candidate {CandidateId} (thumbnail version {VersionNumber}) for production {ProductionId}.",
            actorUserId, candidateId, thumbnail.VersionNumber, production.Id);

        return ToSnapshot(thumbnail, production);
    }

    /// <inheritdoc />
    public async Task<ThumbnailVersionSnapshot> RegenerateThumbnailsAsync(
        Guid productionId, string actorUserId, CancellationToken cancellationToken)
    {
        var production = await LoadAuthorizedProductionAsync(productionId, actorUserId, cancellationToken).ConfigureAwait(false);

        var execution = production.WorkflowExecutions.OrderByDescending(candidate => candidate.CreatedAtUtc).FirstOrDefault()
            ?? throw new InvalidOperationException("No workflow execution exists for this production yet.");
        var step = execution.Steps
            .Where(candidate => candidate.Key == MetadataWorkflowStepKeys.GenerateThumbnails)
            .OrderByDescending(candidate => candidate.AttemptNumber)
            .FirstOrDefault()
            ?? throw new InvalidOperationException("Thumbnails have not been generated yet for this production.");

        var handler = _stepHandlers.SingleOrDefault(candidate => candidate.StepKey == MetadataWorkflowStepKeys.GenerateThumbnails)
            ?? throw new InvalidOperationException("No handler is registered for the GenerateThumbnails workflow step.");

        var now = _timeProvider.GetUtcNow();
        var message = WorkflowStepDispatchMessage.Create(
            production.Id, execution.Id, step.Id, step.Key, step.AttemptNumber, step.InputAssetId, now);

        var outcome = await handler.RunAsync(message, cancellationToken).ConfigureAwait(false);
        if (!outcome.IsSuccess)
        {
            throw new InvalidOperationException($"Regenerating thumbnails failed: {outcome.Failure!.Message}");
        }

        await _workflowExecutionRepository.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        var thumbnail = production.Thumbnails.OrderByDescending(candidate => candidate.VersionNumber).First();
        _logger.LogInformation(
            "User {ActorUserId} requested a new thumbnail generation attempt for production {ProductionId}; created version {VersionNumber}.",
            actorUserId, production.Id, thumbnail.VersionNumber);

        return ToSnapshot(thumbnail, production);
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

    private static ThumbnailVersionSnapshot ToSnapshot(Thumbnail thumbnail, Production production) => new()
    {
        ThumbnailId = thumbnail.Id,
        VersionNumber = thumbnail.VersionNumber,
        Prompt = thumbnail.Prompt,
        SelectedCandidateId = thumbnail.SelectedCandidateId,
        Candidates = thumbnail.Candidates
            .Select(candidate => new ThumbnailCandidateSnapshot
            {
                CandidateId = candidate.Id,
                Prompt = candidate.Prompt,
                Status = candidate.Status,
                PreviewUrl = candidate.AssetId is { } assetId ? DownloadUrl(production.Id, assetId) : null
            })
            .ToArray()
    };

    private static string DownloadUrl(Guid productionId, Guid assetId) => $"/api/assets/{productionId}/{assetId}/download";
}
