namespace AutoCast.Domain.Artifacts;

/// <summary>One candidate title, retained alongside every other candidate for later title-style analytics.</summary>
public sealed record TitleCandidateArtifact
{
    public required Guid Id { get; init; }

    public required string Title { get; init; }

    public required string Style { get; init; }
}

/// <summary>One chapter marker derived from validated video timing.</summary>
public sealed record MetadataChapterArtifact
{
    public required int Order { get; init; }

    public required int StartSeconds { get; init; }

    public required string Title { get; init; }
}

/// <summary>
/// A versioned, structured publication metadata document: every generated title candidate is
/// retained (FR-META-04) alongside the selected one, plus description, tags, thumbnail prompt, and
/// chapters.
/// </summary>
public sealed record PublicationMetadataArtifact : IArtifactDocument
{
    public required int SchemaVersion { get; init; }

    public required int VersionNumber { get; init; }

    public required IReadOnlyList<TitleCandidateArtifact> TitleCandidates { get; init; }

    public required Guid SelectedTitleCandidateId { get; init; }

    public required string Description { get; init; }

    public required IReadOnlyList<string> Tags { get; init; }

    public IReadOnlyList<string> Hashtags { get; init; } = [];

    public required string ThumbnailPrompt { get; init; }

    public string? PlaylistRecommendation { get; init; }

    public string? PinnedCommentDraft { get; init; }

    public required string ShortDescription { get; init; }

    public string? SocialPromotionText { get; init; }

    public IReadOnlyList<MetadataChapterArtifact> Chapters { get; init; } = [];

    public required DateTimeOffset GeneratedAtUtc { get; init; }

    public void Validate()
    {
        var errors = new List<string>();

        if (VersionNumber <= 0)
        {
            errors.Add("VersionNumber must be greater than zero.");
        }

        if (TitleCandidates.Count == 0)
        {
            errors.Add("At least one title candidate is required.");
        }
        else if (TitleCandidates.All(candidate => candidate.Id != SelectedTitleCandidateId))
        {
            errors.Add("SelectedTitleCandidateId must reference one of the title candidates.");
        }

        if (string.IsNullOrWhiteSpace(Description))
        {
            errors.Add("Description is required.");
        }
        else if (Description.Length > 5000)
        {
            errors.Add("Description cannot exceed 5000 characters.");
        }

        if (string.IsNullOrWhiteSpace(ShortDescription))
        {
            errors.Add("ShortDescription is required.");
        }

        if (string.IsNullOrWhiteSpace(ThumbnailPrompt))
        {
            errors.Add("ThumbnailPrompt is required.");
        }

        if (GeneratedAtUtc.Offset != TimeSpan.Zero)
        {
            errors.Add("GeneratedAtUtc must use the UTC offset (+00:00).");
        }

        if (Chapters.Count > 0)
        {
            var expectedOrders = Enumerable.Range(1, Chapters.Count);
            var actualOrders = Chapters.Select(chapter => chapter.Order).OrderBy(order => order);
            if (!actualOrders.SequenceEqual(expectedOrders))
            {
                errors.Add("Chapters must use consecutive, one-based ordering.");
            }
        }

        if (errors.Count > 0)
        {
            throw new ArtifactContractException(errors);
        }
    }
}
