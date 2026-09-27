namespace AutoCast.Application.Metadata;

/// <summary>
/// One generated title candidate, in the context of the full history of every
/// <c>PublicationMetadata</c> version a production has ever had (TASK-META-04, FR-ANALYTICS-04).
/// </summary>
public sealed record TitleHistoryEntry
{
    public required Guid MetadataVersionId { get; init; }
    public required int MetadataVersionNumber { get; init; }
    public required Guid TitleCandidateId { get; init; }
    public required string Title { get; init; }
    public required string Style { get; init; }

    /// <summary>Whether this candidate was the one selected as canonical for its metadata version.</summary>
    public required bool WasSelected { get; init; }

    public required DateTimeOffset CreatedAtUtc { get; init; }
}

/// <summary>
/// Reads the full, append-only history of every title candidate ever generated for a production,
/// across every <c>PublicationMetadata</c> version (TASK-META-04). This is a read-side projection
/// only: the append-only domain model (<c>PublicationMetadata.TitleCandidates</c>, one active
/// selection per version) is not changed by this service, per FR-META-02/FR-ANALYTICS-04 - later
/// title-style-vs-performance analytics reads this history rather than the domain model directly.
/// </summary>
public interface ITitleHistoryService
{
    /// <summary>
    /// Reads every title candidate ever generated for a production, ordered by metadata version then
    /// generation order within that version.
    /// </summary>
    /// <param name="productionId">The production to read title history for.</param>
    /// <param name="actorUserId">The acting user's identifier.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>Every title candidate ever generated, oldest metadata version first; empty when none have been generated yet.</returns>
    /// <exception cref="Abstractions.ProductionNotFoundException">No production with this identifier is visible to <paramref name="actorUserId"/> (missing or not owned).</exception>
    Task<IReadOnlyList<TitleHistoryEntry>> GetTitleHistoryAsync(Guid productionId, string actorUserId, CancellationToken cancellationToken);
}
