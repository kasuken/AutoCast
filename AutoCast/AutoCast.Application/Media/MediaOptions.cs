namespace AutoCast.Application.Media;

/// <summary>
/// The MVP media-pipeline thresholds and guardrails decided in
/// <c>docs/decisions/DISC-02-quality-thresholds.md</c> (final-video validation) and
/// <c>docs/decisions/DISC-07-runpod-wan22-contract.md</c> (Wan 2.2/RunPod guardrails), centrally
/// configured here rather than as magic numbers inline in job code (TASK-MEDIA-02/04/05/09).
/// </summary>
public sealed class MediaOptions
{
    /// <summary>The default synthesis voice used when a channel has no explicit voice provider configuration (Azure AI Speech neural voice, DISC-01).</summary>
    public string DefaultVoiceId { get; init; } = "en-US-JennyNeural";

    /// <summary>The default video-generation provider name used when a channel has no explicit video provider configuration (AGENTS.md: Wan 2.2 on RunPod).</summary>
    public string DefaultVideoProviderName { get; init; } = "RunPod-Wan2.2";

    /// <summary>Wan 2.2's per-scene clip length cap, in seconds (DISC-07).</summary>
    public int MaxSceneDurationSeconds { get; init; } = 6;

    /// <summary>The maximum number of scene renders concurrently in flight per Production (DISC-07).</summary>
    public int MaxConcurrentSceneSubmissionsPerProduction { get; init; } = 3;

    /// <summary>How long a submitted scene render can go without a terminal status before it is treated as stalled (DISC-07).</summary>
    public TimeSpan StalledRenderTimeout { get; init; } = TimeSpan.FromMinutes(20);

    /// <summary>The maximum number of render attempts permitted per scene before it is marked permanently failed (DISC-07).</summary>
    public int MaxAttemptsPerScene { get; init; } = 3;

    /// <summary>The allowed fractional tolerance between the assembled video's actual and expected duration (DISC-02: +/-10%).</summary>
    public decimal FinalVideoDurationTolerance { get; init; } = 0.10m;

    /// <summary>Narration pace, in words per second, used to estimate a script's expected spoken duration (DISC-02: 2.5 wps).</summary>
    public decimal NarrationWordsPerSecond { get; init; } = 2.5m;
}
