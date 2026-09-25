namespace AutoCast.Web.Models;

/// <summary>
/// Operational mode for channel approval gates.
/// </summary>
public enum ApprovalMode
{
    /// <summary>Fully autonomous pipeline: progresses automatically without pausing for human review.</summary>
    FullAuto = 0,

    /// <summary>Review mode: pauses at configured stage gates (topic, script, video, metadata) for approval.</summary>
    ReviewMode = 1
}

/// <summary>
/// Represents the active YouTube channel configuration and status.
/// </summary>
public class ChannelSummary
{
    /// <summary>Unique channel identifier.</summary>
    public Guid Id { get; set; } = Guid.NewGuid();

    /// <summary>Display name of the YouTube channel.</summary>
    public string Name { get; set; } = "TechPulse AI Studio";

    /// <summary>YouTube channel handle.</summary>
    public string Handle { get; set; } = "@TechPulseAI";

    /// <summary>Avatar image URL.</summary>
    public string AvatarUrl { get; set; } = "/images/brand/autocast-mark-1024.png";

    /// <summary>Subscriber count.</summary>
    public int SubscriberCount { get; set; } = 48500;

    /// <summary>Planned publishing frequency (e.g. 3 videos per week).</summary>
    public string PublishingCadence { get; set; } = "3 videos / week (Tue, Thu, Sat)";

    /// <summary>Approval operational mode.</summary>
    public ApprovalMode ApprovalMode { get; set; } = ApprovalMode.ReviewMode;

    /// <summary>Default publishing time in UTC.</summary>
    public string DefaultPublishTimeUtc { get; set; } = "18:00 UTC";

    /// <summary>Configured channel time zone identifier.</summary>
    public string TimeZoneId { get; set; } = "UTC";

    /// <summary>Target audience definition.</summary>
    public string TargetAudience { get; set; } = "Software engineers, AI developers, and tech builders";

    /// <summary>Editorial tone.</summary>
    public string Tone { get; set; } = "Authoritative, insightful, fast-paced, pragmatic";

    /// <summary>Target video length in minutes.</summary>
    public int TargetDurationMinutes { get; set; } = 8;

    /// <summary>Whether YouTube OAuth integration is linked and authorized.</summary>
    public bool IsYouTubeConnected { get; set; } = true;

    /// <summary>Channel status message.</summary>
    public string Status { get; set; } = "Operational";
}

/// <summary>
/// Represents a pending or completed approval request in the Review Mode queue.
/// </summary>
public class ApprovalRequest
{
    /// <summary>Unique approval request ID.</summary>
    public Guid Id { get; set; } = Guid.NewGuid();

    /// <summary>Target production ID.</summary>
    public Guid ProductionId { get; set; }

    /// <summary>Production title.</summary>
    public string ProductionTitle { get; set; } = string.Empty;

    /// <summary>Approval gate type (Topic, Script, Video, Metadata).</summary>
    public string GateType { get; set; } = "Script";

    /// <summary>Timestamp when approval was requested.</summary>
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

    /// <summary>Current status (Pending, Approved, Rejected).</summary>
    public string Status { get; set; } = "Pending";

    /// <summary>Summary of what requires review.</summary>
    public string Summary { get; set; } = string.Empty;

    /// <summary>Quality score from automated checks.</summary>
    public int QualityScore { get; set; } = 92;

    /// <summary>Number of automated review findings.</summary>
    public int FindingsCount { get; set; } = 2;

    /// <summary>Decision notes or review feedback.</summary>
    public string? ReviewerNotes { get; set; }
}

/// <summary>
/// Represents external provider connectivity and health status.
/// </summary>
public class ProviderHealth
{
    /// <summary>Display name of provider.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Category (VideoGenerator, LLM, Voice, Storage, Publishing, Scheduler).</summary>
    public string Category { get; set; } = string.Empty;

    /// <summary>Specific implementation identifier (Wan 2.2 on RunPod, Claude 3.7, ElevenLabs, etc.).</summary>
    public string Implementation { get; set; } = string.Empty;

    /// <summary>Is provider currently reachable and authenticated.</summary>
    public bool IsHealthy { get; set; } = true;

    /// <summary>Observed response latency in milliseconds.</summary>
    public int LatencyMs { get; set; } = 42;

    /// <summary>Status message or quota usage info.</summary>
    public string StatusDetails { get; set; } = "Ready";

    /// <summary>Icon identifier for UI.</summary>
    public string Icon { get; set; } = string.Empty;
}

/// <summary>
/// High level dashboard metrics and telemetry counters.
/// </summary>
public class DashboardMetrics
{
    /// <summary>Total productions currently in the pipeline.</summary>
    public int ActiveProductionsCount { get; set; }

    /// <summary>Number of productions paused waiting for approval.</summary>
    public int PendingApprovalsCount { get; set; }

    /// <summary>Videos published or scheduled this week.</summary>
    public int WeeklyPublishedCount { get; set; }

    /// <summary>Weekly publishing target goal.</summary>
    public int WeeklyGoalCount { get; set; } = 3;

    /// <summary>Overall pipeline run success rate.</summary>
    public double SuccessRatePercent { get; set; } = 98.4;

    /// <summary>Total YouTube views across channel.</summary>
    public long TotalViews { get; set; } = 142850;

    /// <summary>Watch time in hours.</summary>
    public double WatchTimeHours { get; set; } = 8940.5;

    /// <summary>Average audience retention percentage.</summary>
    public double AverageRetentionPercent { get; set; } = 54.2;
}
