namespace AutoCast.Web.Models;

/// <summary>
/// Represents a complete AutoCast production item across its full lifecycle.
/// Central domain entity representing one YouTube video release from idea to upload.
/// </summary>
public class ProductionItem
{
    /// <summary>Unique production identifier.</summary>
    public Guid Id { get; set; } = Guid.NewGuid();

    /// <summary>Channel identifier owning this production.</summary>
    public Guid ChannelId { get; set; }

    /// <summary>Working title of the video production.</summary>
    public string Title { get; set; } = string.Empty;

    /// <summary>Current state machine lifecycle stage.</summary>
    public ProductionState CurrentState { get; set; } = ProductionState.Idea;

    /// <summary>Last successful state before failure or pause.</summary>
    public ProductionState LastSuccessfulState { get; set; } = ProductionState.Idea;

    /// <summary>Target scheduled release date and time in UTC.</summary>
    public DateTime TargetPublishDateUtc { get; set; } = DateTime.UtcNow.AddDays(2);

    /// <summary>Timestamp when the production was initiated.</summary>
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

    /// <summary>Timestamp when state was last modified.</summary>
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;

    /// <summary>Target duration in minutes.</summary>
    public int DurationMinutes { get; set; } = 8;

    /// <summary>Video format ratio (e.g. 16:9 Landscape YouTube).</summary>
    public string Format { get; set; } = "16:9 Landscape";

    /// <summary>Name of the currently running or queued Hangfire background job.</summary>
    public string CurrentJobName { get; set; } = string.Empty;

    /// <summary>Current pipeline completion percentage (0-100).</summary>
    public int ProgressPercentage { get; set; }

    /// <summary>RunPod Serverless Job ID for the Wan 2.2 video generation.</summary>
    public string? RunPodJobId { get; set; }

    /// <summary>YouTube video ID once created.</summary>
    public string? YouTubeVideoId { get; set; }

    /// <summary>URL of the selected thumbnail image.</summary>
    public string? ThumbnailUrl { get; set; }

    /// <summary>Failure reason description if current state is Failed.</summary>
    public string? FailureReason { get; set; }

    /// <summary>Whether this failure is recoverable via retry.</summary>
    public bool IsRetryable { get; set; }

    /// <summary>Indicates if the production is paused awaiting human approval.</summary>
    public bool RequiresApproval { get; set; }

    /// <summary>The approval gate type if currently paused (Topic, Script, Video, Metadata).</summary>
    public string? ApprovalType { get; set; }

    /// <summary>Brief summary of the accepted idea angle.</summary>
    public string TopicAngle { get; set; } = string.Empty;

    /// <summary>Target audience definition for this production.</summary>
    public string TargetAudience { get; set; } = string.Empty;

    /// <summary>AI Disclosure category applied to this production.</summary>
    public string AiDisclosure { get; set; } = "SyntheticVisuals & SyntheticVoice";

    /// <summary>The structured script entity for this production.</summary>
    public ScriptModel? Script { get; set; }

    /// <summary>List of chronological workflow step executions.</summary>
    public List<WorkflowStepModel> Steps { get; set; } = [];

    /// <summary>List of canonical production assets stored in Azure Blob Storage.</summary>
    public List<ProductionAssetModel> Assets { get; set; } = [];

    /// <summary>Generated title candidates.</summary>
    public List<string> TitleCandidates { get; set; } = [];

    /// <summary>Selected final title for YouTube publication.</summary>
    public string? SelectedTitleCandidate { get; set; }

    /// <summary>
    /// The identifier of the real, persisted <c>WorkflowExecution</c> backing this production's
    /// durable workflow (EPIC-WF), when one exists. <see langword="null"/> for productions
    /// rendered purely from in-memory sample data with no durable workflow backing.
    /// </summary>
    public Guid? WorkflowExecutionId { get; set; }
}

/// <summary>
/// Represents one durable workflow step attempt and its telemetry.
/// </summary>
public class WorkflowStepModel
{
    /// <summary>Step order in pipeline.</summary>
    public int StepOrder { get; set; }

    /// <summary>Job or step name (e.g., GenerateTopicJob, ResearchTopicJob, ReviewScriptJob, GenerateVideoJob).</summary>
    public string StepName { get; set; } = string.Empty;

    /// <summary>Execution status (Pending, InProgress, Completed, Failed, Skipped).</summary>
    public string Status { get; set; } = "Pending";

    /// <summary>Step start timestamp in UTC.</summary>
    public DateTime? StartedAtUtc { get; set; }

    /// <summary>Step completion timestamp in UTC.</summary>
    public DateTime? CompletedAtUtc { get; set; }

    /// <summary>Calculated execution duration.</summary>
    public TimeSpan? Duration => (StartedAtUtc.HasValue && CompletedAtUtc.HasValue)
        ? CompletedAtUtc.Value - StartedAtUtc.Value
        : null;

    /// <summary>Attempt number for retry tracking.</summary>
    public int AttemptNumber { get; set; } = 1;

    /// <summary>Name of external AI or media provider invoked.</summary>
    public string ProviderName { get; set; } = string.Empty;

    /// <summary>Diagnostic error message if the step failed.</summary>
    public string? ErrorMessage { get; set; }

    /// <summary>Job execution or correlation ID.</summary>
    public string? JobId { get; set; }

    /// <summary>
    /// The real, persisted workflow-step identifier this row reflects, when it was loaded from
    /// <c>IWorkflowExecutionRepository</c> (EPIC-WF TASK-WF-09) rather than demo data.
    /// </summary>
    public Guid? StepId { get; set; }

    /// <summary>
    /// The real, persisted workflow execution this row belongs to, when it was loaded from
    /// <c>IWorkflowExecutionRepository</c> (EPIC-WF TASK-WF-09). Required alongside
    /// <see cref="StepId"/> to call the retry/approval-decision actions.
    /// </summary>
    public Guid? WorkflowExecutionId { get; set; }

    /// <summary>
    /// Whether this failed step is currently eligible for retry via the "Retry" action
    /// (EPIC-WF TASK-WF-07). Only meaningful when <see cref="Status"/> is <c>Failed</c>.
    /// </summary>
    public bool Retryable { get; set; }

    /// <summary>
    /// A human-readable reference (canonical URI) to the asset this step produced, when the step
    /// succeeded and produced an output asset.
    /// </summary>
    public string? OutputAssetReference { get; set; }
}

/// <summary>
/// The outcome of a workflow step action requested from the UI (retry or approval decision),
/// carrying a user-facing message for the calling MudBlazor snackbar/alert
/// (EPIC-WF TASK-WF-07/TASK-WF-08).
/// </summary>
/// <param name="Success">Whether the action completed successfully.</param>
/// <param name="Message">A human-readable, user-safe summary of the outcome.</param>
public sealed record WorkflowStepActionResult(bool Success, string Message);

/// <summary>
/// Structured script representing the hook, intro, sections, conclusion, and call-to-action.
/// </summary>
public class ScriptModel
{
    /// <summary>Compelling opening hook (first 15 seconds).</summary>
    public string Hook { get; set; } = string.Empty;

    /// <summary>Introduction section setting context.</summary>
    public string Intro { get; set; } = string.Empty;

    /// <summary>Ordered sections breaking down the core content.</summary>
    public List<ScriptSectionModel> Sections { get; set; } = [];

    /// <summary>Conclusion summarizing key takeaways.</summary>
    public string Conclusion { get; set; } = string.Empty;

    /// <summary>Final call-to-action.</summary>
    public string Cta { get; set; } = string.Empty;

    /// <summary>Independent AI review quality score (0-100).</summary>
    public int QualityScore { get; set; } = 92;

    /// <summary>Originality and plagiarism check score (0-100).</summary>
    public int OriginalityScore { get; set; } = 96;

    /// <summary>Structured review findings from the secondary AI review pass.</summary>
    public List<ReviewFinding> ReviewFindings { get; set; } = [];
}

/// <summary>
/// Individual section of a structured script with narration and visual direction for Wan 2.2.
/// </summary>
public class ScriptSectionModel
{
    /// <summary>Scene order index.</summary>
    public int Index { get; set; }

    /// <summary>Section heading.</summary>
    public string Title { get; set; } = string.Empty;

    /// <summary>Voice narration text spoken by TTS.</summary>
    public string Narration { get; set; } = string.Empty;

    /// <summary>Precise visual direction and prompt cues for Wan 2.2 video generation.</summary>
    public string VisualDirection { get; set; } = string.Empty;

    /// <summary>Estimated duration of this scene clip in seconds.</summary>
    public int DurationSeconds { get; set; } = 12;

    /// <summary>RunPod clip rendering status (Queued, Rendering, Ready, Failed).</summary>
    public string ClipStatus { get; set; } = "Ready";

    /// <summary>RunPod task ID for this specific clip.</summary>
    public string? ClipJobId { get; set; }
}

/// <summary>
/// Represents an issue, recommendation, or note from the independent script review stage.
/// </summary>
public class ReviewFinding
{
    /// <summary>Finding category (FactualSupport, Tone, Repetition, Duration, Originality).</summary>
    public string Category { get; set; } = string.Empty;

    /// <summary>Severity level (Pass, Suggestion, Warning, Critical).</summary>
    public string Severity { get; set; } = "Pass";

    /// <summary>Description of the finding.</summary>
    public string Description { get; set; } = string.Empty;

    /// <summary>Recommended correction.</summary>
    public string Recommendation { get; set; } = string.Empty;

    /// <summary>Indicates if this finding passed review criteria.</summary>
    public bool Passed { get; set; } = true;
}

/// <summary>
/// Represents a canonical asset stored in Azure Blob Storage under /channels/{channelId}/productions/{productionId}/.
/// </summary>
public class ProductionAssetModel
{
    /// <summary>Canonical file name (e.g. topic.json, script.json, narration.mp3, video.mp4).</summary>
    public string FileName { get; set; } = string.Empty;

    /// <summary>Blob storage full path.</summary>
    public string BlobPath { get; set; } = string.Empty;

    /// <summary>MIME content type.</summary>
    public string ContentType { get; set; } = string.Empty;

    /// <summary>File size in bytes.</summary>
    public long FileSizeBytes { get; set; }

    /// <summary>SHA-256 Checksum for validation and idempotency.</summary>
    public string Checksum { get; set; } = string.Empty;

    /// <summary>Timestamp created.</summary>
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

    /// <summary>Asset category.</summary>
    public string AssetType { get; set; } = string.Empty;
}
