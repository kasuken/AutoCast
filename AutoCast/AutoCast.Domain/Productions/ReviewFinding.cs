using AutoCast.Domain.Common;
using AutoCast.Domain.Enums;

namespace AutoCast.Domain.Productions;

public sealed class ReviewFinding
{
    private ReviewFinding()
    {
        Description = null!;
    }

    internal ReviewFinding(
        Guid scriptId,
        Guid scriptReviewId,
        Guid? scriptSectionId,
        int artifactVersion,
        ReviewFindingSeverity severity,
        ReviewFindingDisposition disposition,
        string description,
        string? recommendedCorrection)
    {
        Id = Guid.NewGuid();
        ScriptId = scriptId;
        ScriptReviewId = scriptReviewId;
        ScriptSectionId = scriptSectionId;
        ArtifactVersion = DomainGuard.Positive(artifactVersion, nameof(artifactVersion));
        if (!Enum.IsDefined(severity) || !Enum.IsDefined(disposition))
        {
            throw new ArgumentOutOfRangeException(nameof(severity), "The review finding value is not supported.");
        }

        Severity = severity;
        Disposition = disposition;
        Description = DomainGuard.RequiredText(description, nameof(description), 4096);
        RecommendedCorrection = DomainGuard.OptionalText(recommendedCorrection, nameof(recommendedCorrection), 4096);
        if (Disposition == ReviewFindingDisposition.Open && RecommendedCorrection is null)
        {
            throw new ArgumentException("An open review finding requires a recommended correction.", nameof(recommendedCorrection));
        }
    }

    public Guid Id { get; private set; }
    public Guid ScriptId { get; private set; }
    public Guid ScriptReviewId { get; private set; }
    public Guid? ScriptSectionId { get; private set; }
    public int ArtifactVersion { get; private set; }
    public ReviewFindingSeverity Severity { get; private set; }
    public ReviewFindingDisposition Disposition { get; private set; }
    public string Description { get; private set; }
    public string? RecommendedCorrection { get; private set; }

    internal void MarkAddressed()
    {
        if (Disposition != ReviewFindingDisposition.Open)
        {
            throw new DomainRuleViolationException("Only open review findings can be addressed.");
        }

        Disposition = ReviewFindingDisposition.Addressed;
    }

    internal void Waive()
    {
        if (Disposition != ReviewFindingDisposition.Open)
        {
            throw new DomainRuleViolationException("Only open review findings can be waived.");
        }

        Disposition = ReviewFindingDisposition.Waived;
    }
}
