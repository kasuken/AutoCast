namespace AutoCast.Application.Content;

/// <summary>
/// The MVP script-review and duration-estimation thresholds decided in
/// <c>docs/decisions/DISC-02-quality-thresholds.md</c> (TASK-CONTENT-05, TASK-CONTENT-07),
/// centrally configured here rather than as magic numbers inline in job code, so a threshold
/// revision motivated by test-channel observations (DISC-09) is a configuration change to this
/// class's defaults plus a DISC-02 update, not a code change to the jobs that consume it.
/// </summary>
public sealed class ContentQualityOptions
{
    /// <summary>Narration pace, in words per second, used to estimate a script's spoken duration (DISC-02: 2.5 wps / 150 wpm).</summary>
    public decimal NarrationWordsPerSecond { get; init; } = 2.5m;

    /// <summary>
    /// The allowed fractional tolerance (e.g. 0.15 for +/-15%) between a script's estimated
    /// narration duration and the channel's target duration (DISC-02).
    /// </summary>
    public decimal DurationTolerance { get; init; } = 0.15m;

    /// <summary>The number of a channel's most recent prior scripts whose hooks are checked for repetition (DISC-02).</summary>
    public int RepetitionHookHistoryCount { get; init; } = 10;

    /// <summary>
    /// The Jaccard similarity threshold above which a candidate hook is flagged as a repetition
    /// risk against a prior hook (DISC-02: greater than 0.75).
    /// </summary>
    public double RepetitionJaccardThreshold { get; init; } = 0.75;

    /// <summary>
    /// The maximum number of <c>Medium</c>-severity findings a review can carry before it needs
    /// revision (DISC-02), passed through to <see cref="AutoCast.Domain.Artifacts.ReviewDispositionMapper"/>.
    /// </summary>
    public int MaxMediumFindingsBeforeRevision { get; init; } =
        AutoCast.Domain.Artifacts.ReviewDispositionMapper.DefaultMaxMediumFindings;
}
