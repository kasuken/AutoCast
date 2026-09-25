using AutoCast.Domain.Common;
using AutoCast.Domain.Enums;

namespace AutoCast.Domain.Productions;

public sealed class Script
{
    private Script()
    {
        Hook = null!;
        Intro = null!;
        Conclusion = null!;
        CallToAction = null!;
    }

    internal Script(
        Guid productionId,
        int versionNumber,
        string hook,
        string intro,
        IEnumerable<ScriptSectionDraft> sections,
        string conclusion,
        string callToAction,
        DateTimeOffset createdAtUtc)
    {
        Id = Guid.NewGuid();
        ProductionId = productionId;
        VersionNumber = DomainGuard.Positive(versionNumber, nameof(versionNumber));
        Hook = DomainGuard.RequiredText(hook, nameof(hook), 4096);
        Intro = DomainGuard.RequiredText(intro, nameof(intro), 8192);
        Conclusion = DomainGuard.RequiredText(conclusion, nameof(conclusion), 8192);
        CallToAction = DomainGuard.RequiredText(callToAction, nameof(callToAction), 2048);
        CreatedAtUtc = DomainGuard.Utc(createdAtUtc, nameof(createdAtUtc));

        ArgumentNullException.ThrowIfNull(sections);
        var sectionDrafts = sections.ToArray();
        if (sectionDrafts.Any(section => section is null))
        {
            throw new ArgumentException("Script sections cannot contain null entries.", nameof(sections));
        }

        var orderedSections = sectionDrafts.OrderBy(section => section.Order).ToArray();
        if (orderedSections.Length == 0 ||
            orderedSections.Select(section => section.Order).Distinct().Count() != orderedSections.Length ||
            orderedSections.Where((section, index) => section.Order != index + 1).Any())
        {
            throw new ArgumentException("A script requires at least one section with unique, consecutive ordering.", nameof(sections));
        }

        SectionEntries = orderedSections
            .Select(section => new ScriptSection(Id, section.Order, section.Title, section.Narration, section.VisualDirection))
            .ToList();
        Status = ScriptStatus.Draft;
    }

    public Guid Id { get; private set; }
    public Guid ProductionId { get; private set; }
    public int VersionNumber { get; private set; }
    public string Hook { get; private set; }
    public string Intro { get; private set; }
    public string Conclusion { get; private set; }
    public string CallToAction { get; private set; }
    public ScriptStatus Status { get; private set; }
    public DateTimeOffset CreatedAtUtc { get; private set; }

    private List<ScriptSection> SectionEntries { get; set; } = [];
    private List<ScriptReview> ReviewEntries { get; set; } = [];

    public IReadOnlyCollection<ScriptSection> Sections => SectionEntries.AsReadOnly();
    public IReadOnlyCollection<ScriptReview> Reviews => ReviewEntries.AsReadOnly();

    internal void AddReview(
        ReviewDisposition disposition,
        string reviewer,
        IEnumerable<ReviewFindingDraft> findings,
        DateTimeOffset reviewedAtUtc)
    {
        if (Status != ScriptStatus.Draft)
        {
            throw new DomainRuleViolationException("A ready script cannot accept additional reviews.");
        }

        var reviewNumber = ReviewEntries.Count + 1;
        var review = new ScriptReview(
            Id,
            reviewNumber,
            VersionNumber,
            disposition,
            reviewer,
            findings,
            reviewedAtUtc);
        if (review.FindingEntries.Any(finding =>
                finding.ScriptSectionId is { } sectionId &&
                SectionEntries.All(section => section.Id != sectionId)))
        {
            throw new DomainRuleViolationException("A review finding must reference a section in this script.");
        }

        ReviewEntries.Add(review);
    }

    internal void MarkReady()
    {
        if (Status != ScriptStatus.Draft)
        {
            throw new DomainRuleViolationException("Only draft scripts can be made ready.");
        }

        var latestReview = ReviewEntries.OrderByDescending(review => review.ReviewNumber).FirstOrDefault();
        if (latestReview is null ||
            latestReview.ArtifactVersion != VersionNumber ||
            latestReview.Disposition is not (ReviewDisposition.Pass or ReviewDisposition.Overridden) ||
            latestReview.FindingEntries.Any(finding =>
                finding.Disposition == ReviewFindingDisposition.Open &&
                finding.Severity >= ReviewFindingSeverity.High))
        {
            throw new DomainRuleViolationException(
                "A script requires a passing review of its current version before it can be marked ready.");
        }

        Status = ScriptStatus.Ready;
    }
}
