using AutoCast.Domain.Enums;

namespace AutoCast.Domain.Artifacts;

/// <summary>
/// Applies the script-review disposition mapping exactly as decided in
/// <c>docs/decisions/DISC-02-quality-thresholds.md</c> (TASK-CONTENT-05): a pure function of a set
/// of finding severities, with no side effects, so both a review provider adapter (computing a
/// disposition for the findings it produced) and <c>ReviewScriptJob</c> (recomputing the final
/// disposition after merging in deterministic checks the provider could not have known about, such
/// as hook repetition and narration-duration tolerance) apply the identical rule.
/// </summary>
public static class ReviewDispositionMapper
{
    /// <summary>
    /// The default maximum number of <see cref="ReviewFindingSeverity.Medium"/> findings a review
    /// can carry before it needs revision, per DISC-02.
    /// </summary>
    public const int DefaultMaxMediumFindings = 3;

    /// <summary>
    /// Computes the <see cref="ReviewDisposition"/> for a set of finding severities.
    /// </summary>
    /// <param name="severities">The severity of every open finding under consideration.</param>
    /// <param name="maxMediumFindings">
    /// The maximum number of <see cref="ReviewFindingSeverity.Medium"/> findings allowed before the
    /// review needs revision; defaults to <see cref="DefaultMaxMediumFindings"/> (DISC-02).
    /// </param>
    /// <returns>
    /// <see cref="ReviewDisposition.Reject"/> when any finding is <see cref="ReviewFindingSeverity.Critical"/>;
    /// otherwise <see cref="ReviewDisposition.NeedsRevision"/> when any finding is
    /// <see cref="ReviewFindingSeverity.High"/>, or when there are more than
    /// <paramref name="maxMediumFindings"/> <see cref="ReviewFindingSeverity.Medium"/> findings;
    /// otherwise <see cref="ReviewDisposition.Pass"/>.
    /// </returns>
    public static ReviewDisposition Compute(
        IEnumerable<ReviewFindingSeverity> severities, int maxMediumFindings = DefaultMaxMediumFindings)
    {
        ArgumentNullException.ThrowIfNull(severities);
        if (maxMediumFindings < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(maxMediumFindings), maxMediumFindings, "The maximum medium-finding count cannot be negative.");
        }

        var materialized = severities as ICollection<ReviewFindingSeverity> ?? severities.ToArray();

        if (materialized.Any(severity => severity == ReviewFindingSeverity.Critical))
        {
            return ReviewDisposition.Reject;
        }

        if (materialized.Any(severity => severity == ReviewFindingSeverity.High))
        {
            return ReviewDisposition.NeedsRevision;
        }

        if (materialized.Count(severity => severity == ReviewFindingSeverity.Medium) > maxMediumFindings)
        {
            return ReviewDisposition.NeedsRevision;
        }

        return ReviewDisposition.Pass;
    }
}
