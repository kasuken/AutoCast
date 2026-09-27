using AutoCast.Application.Abstractions;

namespace AutoCast.Application.Metadata;

/// <summary>Default <see cref="ITitleHistoryService"/> implementation (TASK-META-04).</summary>
public sealed class TitleHistoryService(
    IWorkflowExecutionRepository workflowExecutionRepository,
    IChannelRepository channelRepository) : ITitleHistoryService
{
    private readonly IWorkflowExecutionRepository _workflowExecutionRepository =
        workflowExecutionRepository ?? throw new ArgumentNullException(nameof(workflowExecutionRepository));

    private readonly IChannelRepository _channelRepository =
        channelRepository ?? throw new ArgumentNullException(nameof(channelRepository));

    /// <inheritdoc />
    public async Task<IReadOnlyList<TitleHistoryEntry>> GetTitleHistoryAsync(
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

        return production.PublicationMetadataVersions
            .OrderBy(metadata => metadata.VersionNumber)
            .SelectMany(metadata => metadata.TitleCandidates
                .OrderBy(candidate => candidate.CreatedAtUtc)
                .Select(candidate => new TitleHistoryEntry
                {
                    MetadataVersionId = metadata.Id,
                    MetadataVersionNumber = metadata.VersionNumber,
                    TitleCandidateId = candidate.Id,
                    Title = candidate.Title,
                    Style = candidate.Style,
                    WasSelected = candidate.Id == metadata.SelectedTitleCandidateId,
                    CreatedAtUtc = candidate.CreatedAtUtc
                }))
            .ToArray();
    }
}
