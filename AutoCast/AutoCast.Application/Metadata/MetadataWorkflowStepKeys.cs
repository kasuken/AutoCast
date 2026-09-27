namespace AutoCast.Application.Metadata;

/// <summary>
/// The stable <c>WorkflowStepDispatchMessage.StepKey</c> values used by the publication-metadata
/// pipeline stages (EPIC-META): thumbnail candidate generation, structured metadata generation,
/// video-timing-derived chapters, and narration-timing-derived captions.
/// </summary>
public static class MetadataWorkflowStepKeys
{
    /// <summary>The step that generates thumbnail candidates for the current production (TASK-META-01).</summary>
    public const string GenerateThumbnails = "generate-thumbnails";

    /// <summary>The step that generates structured publication metadata (title candidates, description, tags, ...) (TASK-META-03).</summary>
    public const string GenerateMetadata = "generate-metadata";

    /// <summary>The step that derives chapter markers from the validated final-video duration (TASK-META-05).</summary>
    public const string GenerateChapters = "generate-chapters";

    /// <summary>The step that derives and uploads timed SRT captions from the narration audio duration (TASK-META-06).</summary>
    public const string GenerateCaptions = "generate-captions";
}
