using AutoCast.Domain.Common;

namespace AutoCast.Domain.Productions;

public sealed class PublicationMetadata
{
    private PublicationMetadata()
    {
        Description = null!;
        ThumbnailPrompt = null!;
    }

    internal PublicationMetadata(
        Guid productionId,
        int versionNumber,
        string description,
        IEnumerable<string> tags,
        IEnumerable<string> hashtags,
        string thumbnailPrompt,
        string? playlistRecommendation,
        string? pinnedCommentDraft,
        string? shortDescription,
        string? socialPromotionText,
        DateTimeOffset createdAtUtc)
    {
        Id = Guid.NewGuid();
        ProductionId = productionId;
        VersionNumber = DomainGuard.Positive(versionNumber, nameof(versionNumber));
        Description = DomainGuard.RequiredText(description, nameof(description), 5000);
        Tags = DomainGuard.RequiredTexts(tags, nameof(tags), 100).ToList();
        Hashtags = DomainGuard.RequiredTexts(hashtags, nameof(hashtags), 100).ToList();
        ThumbnailPrompt = DomainGuard.RequiredText(thumbnailPrompt, nameof(thumbnailPrompt), 4096);
        PlaylistRecommendation = DomainGuard.OptionalText(playlistRecommendation, nameof(playlistRecommendation), 256);
        PinnedCommentDraft = DomainGuard.OptionalText(pinnedCommentDraft, nameof(pinnedCommentDraft), 2000);
        ShortDescription = DomainGuard.OptionalText(shortDescription, nameof(shortDescription), 1000);
        SocialPromotionText = DomainGuard.OptionalText(socialPromotionText, nameof(socialPromotionText), 2000);
        CreatedAtUtc = DomainGuard.Utc(createdAtUtc, nameof(createdAtUtc));
    }

    public Guid Id { get; private set; }
    public Guid ProductionId { get; private set; }
    public int VersionNumber { get; private set; }
    public Guid? SelectedTitleCandidateId { get; private set; }
    public string Description { get; private set; }
    public string ThumbnailPrompt { get; private set; }
    public string? PlaylistRecommendation { get; private set; }
    public string? PinnedCommentDraft { get; private set; }
    public string? ShortDescription { get; private set; }
    public string? SocialPromotionText { get; private set; }
    public DateTimeOffset CreatedAtUtc { get; private set; }

    private List<string> Tags { get; set; } = [];
    private List<string> Hashtags { get; set; } = [];
    private List<TitleCandidate> TitleEntries { get; set; } = [];
    private List<MetadataChapter> ChapterEntries { get; set; } = [];

    public IReadOnlyCollection<string> TagNames => Tags.AsReadOnly();
    public IReadOnlyCollection<string> HashtagNames => Hashtags.AsReadOnly();
    public IReadOnlyCollection<TitleCandidate> TitleCandidates => TitleEntries.AsReadOnly();
    public IReadOnlyCollection<MetadataChapter> Chapters => ChapterEntries.AsReadOnly();

    internal TitleCandidate AddTitleCandidate(string title, string style, DateTimeOffset createdAtUtc)
    {
        if (TitleEntries.Any(candidate => string.Equals(candidate.Title, title.Trim(), StringComparison.OrdinalIgnoreCase)))
        {
            throw new DomainRuleViolationException("A title candidate cannot be duplicated within the same metadata version.");
        }

        var candidate = new TitleCandidate(Id, title, style, createdAtUtc);
        TitleEntries.Add(candidate);
        return candidate;
    }

    internal void SelectTitleCandidate(Guid candidateId)
    {
        if (TitleEntries.All(candidate => candidate.Id != candidateId))
        {
            throw new DomainRuleViolationException("The selected title must belong to this metadata version.");
        }

        SelectedTitleCandidateId = candidateId;
    }

    internal MetadataChapter AddChapter(int order, int startSeconds, string title)
    {
        if (ChapterEntries.Any(chapter => chapter.Order == order) ||
            ChapterEntries.Any(chapter => chapter.StartSeconds == startSeconds))
        {
            throw new DomainRuleViolationException("Chapter order and start time must be unique.");
        }

        if (ChapterEntries.Any(chapter => chapter.StartSeconds > startSeconds))
        {
            throw new DomainRuleViolationException("Chapters must be added in ascending start-time order.");
        }

        var chapter = new MetadataChapter(Id, order, startSeconds, title);
        ChapterEntries.Add(chapter);
        return chapter;
    }

    internal void ValidateReady()
    {
        if (TitleEntries.Count == 0 || SelectedTitleCandidateId is null)
        {
            throw new DomainRuleViolationException("Publication metadata requires title alternatives and a selected title.");
        }

        var orderedChapters = ChapterEntries.OrderBy(chapter => chapter.Order).ToArray();
        if (orderedChapters.Where((chapter, index) => chapter.Order != index + 1).Any())
        {
            throw new DomainRuleViolationException("Publication metadata chapter ordering must be consecutive.");
        }
    }
}
