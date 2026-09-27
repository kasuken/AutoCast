using AutoCast.Domain.Enums;

namespace AutoCast.Domain.Artifacts;

/// <summary>A single review finding raised against one script section.</summary>
public sealed record ReviewFindingArtifact
{
    /// <summary>
    /// The script section this finding applies to, or <see langword="null"/> for a holistic
    /// finding not tied to a single section (e.g. a hook-repetition risk, or an overall duration
    /// finding).
    /// </summary>
    public Guid? ScriptSectionId { get; init; }

    public required ReviewFindingSeverity Severity { get; init; }

    public required ReviewFindingDisposition Disposition { get; init; }

    public required string Description { get; init; }

    public string? RecommendedCorrection { get; init; }
}

/// <summary>
/// A versioned, structured script review produced by the second-pass review provider (FR-SCRIPT-05),
/// checking hallucinations, repetition, tone, duration, and source quality before rendering.
/// </summary>
public sealed record ScriptReviewArtifact : IArtifactDocument
{
    public required int SchemaVersion { get; init; }

    public required int ArtifactVersion { get; init; }

    public required int ReviewNumber { get; init; }

    public required ReviewDisposition Disposition { get; init; }

    public required string Reviewer { get; init; }

    public required DateTimeOffset ReviewedAtUtc { get; init; }

    public required IReadOnlyList<ReviewFindingArtifact> Findings { get; init; }

    /// <summary>
    /// Records how this review was produced (TASK-CONTENT-08): the provider, model, and prompt
    /// version, so a later audit can trace an automated review back to the exact call that
    /// generated it. <see langword="null"/> for a manual/human review.
    /// </summary>
    public ArtifactProvenance? Provenance { get; init; }

    public static ScriptReviewArtifact Create(
        int artifactVersion,
        ReviewDisposition disposition,
        string reviewer,
        DateTimeOffset reviewedAtUtc,
        IReadOnlyList<ReviewFindingArtifact> findings,
        int reviewNumber = 1,
        ArtifactProvenance? provenance = null)
    {
        var artifact = new ScriptReviewArtifact
        {
            SchemaVersion = 1,
            ArtifactVersion = artifactVersion,
            ReviewNumber = reviewNumber,
            Disposition = disposition,
            Reviewer = reviewer,
            ReviewedAtUtc = reviewedAtUtc,
            Findings = findings,
            Provenance = provenance
        };
        artifact.Validate();
        return artifact;
    }

    public void Validate()
    {
        var errors = new List<string>();

        if (ArtifactVersion <= 0)
        {
            errors.Add("ArtifactVersion must be greater than zero.");
        }

        if (ReviewNumber <= 0)
        {
            errors.Add("ReviewNumber must be greater than zero.");
        }

        if (string.IsNullOrWhiteSpace(Reviewer))
        {
            errors.Add("Reviewer is required.");
        }

        if (ReviewedAtUtc.Offset != TimeSpan.Zero)
        {
            errors.Add("ReviewedAtUtc must use the UTC offset (+00:00).");
        }

        if (Disposition != ReviewDisposition.Pass && Findings.Count == 0)
        {
            errors.Add("A review that is not a Pass must include at least one finding.");
        }

        Provenance?.Validate(errors, nameof(Provenance));

        if (errors.Count > 0)
        {
            throw new ArtifactContractException(errors);
        }
    }
}
