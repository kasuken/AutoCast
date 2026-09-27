namespace AutoCast.Application.Storage;

/// <summary>
/// The generated-data retention windows decided in <c>docs/decisions/DISC-04-retention-policy.md</c>,
/// kept as configuration rather than inline constants so they can be tightened or loosened from
/// test-channel/cost observations without a code change to the (future) sweep job that reads them.
/// </summary>
/// <remarks>
/// This type only holds the decided windows; DISC-04's scheduled cleanup sweep itself (the recurring
/// job that walks superseded/failed/raw-trace data and applies these windows) is not part of this
/// storage epic and is left for the epic that adds it - ownership of "what counts as superseded or
/// failed" stays with the domain layer (<c>ProductionAsset</c>, <c>VideoRender</c> status) per
/// DISC-04's "Mechanics" section, not with the storage adapter.
/// </remarks>
public sealed class RetentionOptions
{
    /// <summary>Gets the fully-qualified configuration section name.</summary>
    public const string SectionName = "Retention";

    /// <summary>
    /// How long a superseded artifact version (a prior script/thumbnail/metadata version after a
    /// newer one is accepted) is kept before a sweep may remove it. DISC-04 default: 90 days.
    /// </summary>
    public int SupersededArtifactRetentionDays { get; set; } = 90;

    /// <summary>
    /// How long a failed or cancelled scene clip / render attempt is kept before a sweep may remove
    /// it, so a failure can still be diagnosed. DISC-04 default: 30 days.
    /// </summary>
    public int FailedRenderRetentionDays { get; set; } = 30;

    /// <summary>
    /// How long a raw provider prompt/response trace is kept before a sweep may remove it (the
    /// canonical structured artifact derived from it is never subject to this window).
    /// DISC-04 default: 30 days.
    /// </summary>
    public int RawProviderTraceRetentionDays { get; set; } = 30;

    /// <summary>
    /// The Blob Storage soft-delete recovery window applied to every swept blob, so an accidental
    /// early sweep is still recoverable. DISC-04 default: 14 days.
    /// </summary>
    public int SoftDeleteRecoveryWindowDays { get; set; } = 14;
}
