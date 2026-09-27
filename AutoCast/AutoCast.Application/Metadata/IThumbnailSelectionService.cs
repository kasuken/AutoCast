using AutoCast.Domain.Enums;

namespace AutoCast.Application.Metadata;

/// <summary>A read-only, authorization-safe projection of one thumbnail candidate for the Production detail page.</summary>
public sealed record ThumbnailCandidateSnapshot
{
    public required Guid CandidateId { get; init; }
    public required string Prompt { get; init; }
    public required ThumbnailCandidateStatus Status { get; init; }

    /// <summary>The relative preview/download URL for this candidate's image, once ready; otherwise <see langword="null"/>.</summary>
    public string? PreviewUrl { get; init; }
}

/// <summary>A read-only projection of one <c>Thumbnail</c> generation version and its candidates.</summary>
public sealed record ThumbnailVersionSnapshot
{
    public required Guid ThumbnailId { get; init; }
    public required int VersionNumber { get; init; }
    public required string Prompt { get; init; }
    public Guid? SelectedCandidateId { get; init; }
    public required IReadOnlyList<ThumbnailCandidateSnapshot> Candidates { get; init; }
}

/// <summary>
/// Reads and mutates a production's thumbnail candidates on behalf of an authenticated user
/// (TASK-META-02): selecting a ready candidate as canonical, or requesting an entirely new
/// generation attempt when the operator wants different candidates.
/// </summary>
public interface IThumbnailSelectionService
{
    /// <summary>
    /// Reads the production's most recently generated <c>Thumbnail</c> version and its candidates.
    /// </summary>
    /// <param name="productionId">The production to read thumbnail status for.</param>
    /// <param name="actorUserId">The acting user's identifier.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The latest thumbnail version's snapshot, or <see langword="null"/> when no thumbnail has been generated yet - an explicit empty state, not an error.</returns>
    /// <exception cref="Abstractions.ProductionNotFoundException">No production with this identifier is visible to <paramref name="actorUserId"/> (missing or not owned).</exception>
    Task<ThumbnailVersionSnapshot?> GetLatestThumbnailAsync(Guid productionId, string actorUserId, CancellationToken cancellationToken);

    /// <summary>
    /// Selects a <c>Ready</c> thumbnail candidate as the production's canonical thumbnail, after
    /// re-verifying its already-uploaded image asset's checksum against Blob Storage.
    /// </summary>
    /// <param name="productionId">The owning production.</param>
    /// <param name="thumbnailId">The thumbnail version the candidate belongs to.</param>
    /// <param name="candidateId">The candidate to select.</param>
    /// <param name="actorUserId">The acting user's identifier.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The updated thumbnail version snapshot.</returns>
    /// <exception cref="InvalidOperationException">No production with this identifier exists.</exception>
    /// <exception cref="UnauthorizedAccessException"><paramref name="actorUserId"/> does not own the channel that owns this production.</exception>
    /// <exception cref="Domain.Common.DomainRuleViolationException">The thumbnail/candidate does not exist, or the candidate is not <see cref="ThumbnailCandidateStatus.Ready"/>.</exception>
    /// <exception cref="Abstractions.ThumbnailCandidateUnavailableException">The candidate's uploaded image asset is missing or its checksum no longer matches.</exception>
    Task<ThumbnailVersionSnapshot> SelectCandidateAsync(
        Guid productionId, Guid thumbnailId, Guid candidateId, string actorUserId, CancellationToken cancellationToken);

    /// <summary>
    /// Requests a brand-new thumbnail generation attempt (a new <c>Thumbnail</c> version) for the
    /// production, without mutating any prior version - for when the operator wants different
    /// candidates than an existing generation offered.
    /// </summary>
    /// <param name="productionId">The owning production.</param>
    /// <param name="actorUserId">The acting user's identifier.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The newly generated thumbnail version's snapshot.</returns>
    /// <exception cref="InvalidOperationException">No production exists, no workflow execution exists yet, or the generation attempt failed.</exception>
    /// <exception cref="UnauthorizedAccessException"><paramref name="actorUserId"/> does not own the channel that owns this production.</exception>
    Task<ThumbnailVersionSnapshot> RegenerateThumbnailsAsync(Guid productionId, string actorUserId, CancellationToken cancellationToken);
}
