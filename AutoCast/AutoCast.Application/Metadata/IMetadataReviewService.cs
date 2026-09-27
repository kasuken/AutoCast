namespace AutoCast.Application.Metadata;

/// <summary>One title candidate as shown on the Production detail page's metadata review panel.</summary>
public sealed record TitleCandidateSnapshot
{
    public required Guid Id { get; init; }
    public required string Title { get; init; }
    public required string Style { get; init; }
    public required bool IsSelected { get; init; }
}

/// <summary>One chapter marker as shown on the Production detail page's metadata review panel.</summary>
public sealed record ChapterSnapshot
{
    public required int Order { get; init; }
    public required int StartSeconds { get; init; }
    public required string Title { get; init; }
}

/// <summary>A read-only, authorization-safe projection of the production's most recent <c>PublicationMetadata</c> version.</summary>
public sealed record PublicationMetadataSnapshot
{
    public required Guid MetadataId { get; init; }
    public required int VersionNumber { get; init; }
    public required string Description { get; init; }
    public required IReadOnlyList<string> Tags { get; init; }
    public required IReadOnlyList<string> Hashtags { get; init; }
    public required string ThumbnailPrompt { get; init; }
    public string? PlaylistRecommendation { get; init; }
    public string? PinnedCommentDraft { get; init; }
    public required string ShortDescription { get; init; }
    public string? SocialPromotionText { get; init; }
    public required IReadOnlyList<TitleCandidateSnapshot> TitleCandidates { get; init; }
    public required IReadOnlyList<ChapterSnapshot> Chapters { get; init; }
}

/// <summary>A read-only projection of whether canonical captions exist for the current ready script version.</summary>
public sealed record CaptionsStatusSnapshot
{
    public required bool Exists { get; init; }
    public int? ScriptVersionNumber { get; init; }
    public string? DownloadUrl { get; init; }
}

/// <summary>The combined metadata-review state for the Production detail page (TASK-META-07).</summary>
public sealed record MetadataReviewSnapshot
{
    public required Guid ProductionId { get; init; }

    /// <summary><see langword="null"/> when no publication metadata has been generated yet - an explicit empty state, not an error.</summary>
    public PublicationMetadataSnapshot? Metadata { get; init; }

    public required CaptionsStatusSnapshot Captions { get; init; }
}

/// <summary>
/// Reads and edits a production's publication metadata on behalf of an authenticated user
/// (TASK-META-07): selecting among already-generated title alternatives, and editing the free-text
/// metadata fields. Both mutations follow the same "never overwrite a past version" rule TASK-META-03
/// established: <see cref="UpdateMetadataAsync"/> always creates a brand-new <c>PublicationMetadata</c>
/// version rather than mutating the one being edited.
/// </summary>
public interface IMetadataReviewService
{
    /// <summary>
    /// Reads the production's most recent publication metadata version (title candidates, description,
    /// tags, chapters) and its captions status.
    /// </summary>
    /// <exception cref="Abstractions.ProductionNotFoundException">No production with this identifier is visible to <paramref name="actorUserId"/> (missing or not owned).</exception>
    Task<MetadataReviewSnapshot> GetReviewAsync(Guid productionId, string actorUserId, CancellationToken cancellationToken);

    /// <summary>
    /// Selects a different title candidate within an existing metadata version (no new version is
    /// created: <c>PublicationMetadata.SelectTitleCandidate</c> already supports re-selecting among a
    /// version's existing candidates).
    /// </summary>
    /// <exception cref="InvalidOperationException">No production/metadata version with this identifier exists.</exception>
    /// <exception cref="UnauthorizedAccessException"><paramref name="actorUserId"/> does not own the channel that owns this production.</exception>
    /// <exception cref="Domain.Common.DomainRuleViolationException">The title candidate does not belong to this metadata version.</exception>
    Task<PublicationMetadataSnapshot> SelectTitleAsync(
        Guid productionId, Guid metadataId, Guid titleCandidateId, string actorUserId, CancellationToken cancellationToken);

    /// <summary>
    /// Edits the free-text metadata fields, persisting the result as a brand-new
    /// <c>PublicationMetadata</c> version that carries forward the edited metadata's title
    /// candidates/selection (matched by title text, since a fresh version assigns its own candidate
    /// identifiers) but never its chapters - a later <c>GenerateChaptersJob</c> run derives those
    /// afresh for the new version, if needed.
    /// </summary>
    /// <exception cref="InvalidOperationException">No production/metadata version with this identifier exists, or it is not the current (most recent) version.</exception>
    /// <exception cref="UnauthorizedAccessException"><paramref name="actorUserId"/> does not own the channel that owns this production.</exception>
    Task<PublicationMetadataSnapshot> UpdateMetadataAsync(
        Guid productionId,
        Guid metadataId,
        string description,
        IReadOnlyList<string> tags,
        IReadOnlyList<string> hashtags,
        string shortDescription,
        string? socialPromotionText,
        string actorUserId,
        CancellationToken cancellationToken);
}
