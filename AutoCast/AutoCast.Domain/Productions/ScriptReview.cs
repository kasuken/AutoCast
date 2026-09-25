using AutoCast.Domain.Common;
using AutoCast.Domain.Enums;

namespace AutoCast.Domain.Productions;

public sealed class ScriptReview
{
    private ScriptReview()
    {
    }

    internal ScriptReview(
        Guid scriptId,
        int reviewNumber,
        int artifactVersion,
        ReviewDisposition disposition,
        string reviewer,
        IEnumerable<ReviewFindingDraft> findings,
        DateTimeOffset reviewedAtUtc)
    {
        Id = Guid.NewGuid();
        ScriptId = scriptId;
        ReviewNumber = DomainGuard.Positive(reviewNumber, nameof(reviewNumber));
        ArtifactVersion = DomainGuard.Positive(artifactVersion, nameof(artifactVersion));
        if (!Enum.IsDefined(disposition))
        {
            throw new ArgumentOutOfRangeException(nameof(disposition));
        }

        Disposition = disposition;
        Reviewer = DomainGuard.RequiredText(reviewer, nameof(reviewer), 256);
        ReviewedAtUtc = DomainGuard.Utc(reviewedAtUtc, nameof(reviewedAtUtc));
        ArgumentNullException.ThrowIfNull(findings);
        var findingDrafts = findings.ToList();
        if (findingDrafts.Any(finding => finding is null))
        {
            throw new ArgumentException("Review findings cannot contain null entries.", nameof(findings));
        }

        Findings = findingDrafts.Select(finding => new ReviewFinding(
            scriptId,
            Id,
            finding.ScriptSectionId,
            artifactVersion,
            finding.Severity,
            finding.Disposition,
            finding.Description,
            finding.RecommendedCorrection)).ToList();

        if (Disposition == ReviewDisposition.Pass &&
            Findings.Any(finding => finding.Disposition == ReviewFindingDisposition.Open &&
                                    finding.Severity >= ReviewFindingSeverity.High))
        {
            throw new DomainRuleViolationException("A passing review cannot contain open high-severity findings.");
        }
    }

    public Guid Id { get; private set; }
    public Guid ScriptId { get; private set; }
    public int ReviewNumber { get; private set; }
    public int ArtifactVersion { get; private set; }
    public ReviewDisposition Disposition { get; private set; }
    public string Reviewer { get; private set; } = null!;
    public DateTimeOffset ReviewedAtUtc { get; private set; }

    private List<ReviewFinding> Findings { get; set; } = [];

    public IReadOnlyCollection<ReviewFinding> FindingEntries => Findings.AsReadOnly();
}

public sealed record ReviewFindingDraft(
    Guid? ScriptSectionId,
    ReviewFindingSeverity Severity,
    ReviewFindingDisposition Disposition,
    string Description,
    string? RecommendedCorrection);
