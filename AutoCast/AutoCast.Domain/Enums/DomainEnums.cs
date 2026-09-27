namespace AutoCast.Domain.Enums;

public enum AiDisclosureLevel
{
    None = 1,
    ProductionAssistance,
    SyntheticVoice,
    SyntheticVisuals,
    RealisticSyntheticContent,
    RequiresPlatformDisclosure
}

public enum ApprovalDecision
{
    Pending = 1,
    Approved,
    Rejected,
    Invalidated
}

public enum ApprovalGate
{
    Topic = 1,
    Script,
    Video,
    Metadata
}

public enum ApprovalMode
{
    FullAuto = 1,
    ReviewMode
}

public enum AnalyticsSnapshotKind
{
    Channel = 1,
    Publication
}

public enum CalendarSlotStatus
{
    Planned = 1,
    Cancelled,
    Completed
}

public enum ChannelMemoryKind
{
    EditorialPreference = 1,
    PerformanceInsight,
    AvoidTopic,
    BrandGuideline
}

public enum ContentIdeaProvenanceKind
{
    Manual = 1,
    Generated
}

public enum ContentIdeaStatus
{
    Draft = 1,
    Scheduled,
    Accepted,
    Rejected,
    InProduction
}

public enum ProductionAssetKind
{
    Topic = 1,
    Research,
    Script,
    Narration,
    SceneClip,
    FinalVideo,
    Thumbnail,
    Captions,
    PublicationMetadata,
    Other
}

public enum ProductionState
{
    Idea = 1,
    Researching,
    ScriptDraft,
    ScriptReview,
    ScriptReady,
    Rendering,
    VideoReady,
    MetadataReady,
    Uploading,
    Scheduled,
    Published,
    Failed,
    WaitingForApproval,
    Cancelled
}

public enum ProductionStateTransitionKind
{
    Advanced = 1,
    Failed,
    ApprovalPaused,
    ApprovalResumed,
    Retried,
    Cancelled,
    ApprovalRejected
}

public enum PublicationPrivacy
{
    Private = 1,
    Unlisted,
    Public
}

public enum PublicationStatus
{
    Created = 1,
    Uploading,
    Uploaded,
    Scheduled,
    Published,
    PartialFailure,
    Failed,
    Cancelled
}

public enum ProviderKind
{
    LanguageModel = 1,
    Research,
    Voice,
    Image,
    Video,
    Thumbnail
}

public enum ResearchDocumentStatus
{
    Draft = 1,
    Ready,
    Insufficient
}

public enum ReviewDisposition
{
    Pass = 1,
    NeedsRevision,
    Reject,
    Overridden
}

public enum ReviewFindingDisposition
{
    Open = 1,
    Addressed,
    Waived
}

public enum ReviewFindingSeverity
{
    Low = 1,
    Medium,
    High,
    Critical
}

public enum ScriptStatus
{
    Draft = 1,
    Ready
}

/// <summary>
/// The lifecycle status of a single <c>SceneBrief</c>'s remote render job, tracked independently of
/// the owning <c>VideoRender</c>'s own rollup status (EPIC-MEDIA TASK-MEDIA-04/05/06): Wan 2.2
/// renders one short clip per scene, so each scene needs its own submit/poll/complete/fail state.
/// </summary>
public enum SceneRenderStatus
{
    /// <summary>No remote render job has been submitted for this scene yet (or a prior attempt failed and a retry has not been submitted yet).</summary>
    Pending = 1,

    /// <summary>A remote render job has been submitted and accepted but has not started running.</summary>
    Submitted,

    /// <summary>The remote render job is actively running.</summary>
    Running,

    /// <summary>The remote render job finished successfully and its clip has been attached.</summary>
    Completed,

    /// <summary>The remote render job finished unsuccessfully, timed out, or exhausted its retry attempts.</summary>
    Failed
}

public enum ThumbnailCandidateStatus
{
    Generating = 1,
    Ready,
    Failed,
    Selected
}

public enum VideoRenderStatus
{
    Created = 1,
    Submitted,
    Running,
    Completed,
    Failed,
    Cancelled
}

public enum WorkflowExecutionStatus
{
    Created = 1,
    Running,
    WaitingForApproval,
    Completed,
    Failed,
    Cancelled
}

public enum WorkflowStepStatus
{
    Pending = 1,
    Running,
    Succeeded,
    Failed,
    WaitingForApproval,
    Cancelled
}
