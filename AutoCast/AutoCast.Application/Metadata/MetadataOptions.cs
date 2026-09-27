namespace AutoCast.Application.Metadata;

/// <summary>
/// The MVP publication-metadata pipeline thresholds and guardrails (EPIC-META), centrally configured
/// here rather than as magic numbers inline in job code, per the same convention as
/// <c>AutoCast.Application.Media.MediaOptions</c>.
/// </summary>
public sealed class MetadataOptions
{
    /// <summary>The number of thumbnail candidates generated per <c>GenerateThumbnailsJob</c> run, absent a channel-specific override (TASK-META-01).</summary>
    public int ThumbnailCandidateCount { get; init; } = 3;

    /// <summary>The number of title candidates requested per metadata generation (TASK-META-03/04).</summary>
    public int TitleCandidateCount { get; init; } = 3;

    /// <summary>
    /// Narration pace, in words per second, used to model each script segment's relative share of
    /// spoken time (DISC-02: 2.5 wps). Chapter (TASK-META-05) and caption (TASK-META-06) timing scale
    /// these word-count-derived proportions against the actual validated video/narration duration
    /// rather than using this pace to estimate an absolute duration - the constant-pace assumption is
    /// what justifies treating word count as a timing proxy at all, but the specific pace value
    /// cancels out of the resulting proportions.
    /// </summary>
    public decimal NarrationWordsPerSecond { get; init; } = 2.5m;
}
