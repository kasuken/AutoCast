namespace AutoCast.Application.Media;

/// <summary>
/// The stable <c>WorkflowStepDispatchMessage.StepKey</c> values used by the media-production
/// pipeline stages (EPIC-MEDIA): narration synthesis, per-scene RunPod submission/polling/clip
/// capture, FFmpeg assembly, and final-video validation.
/// </summary>
public static class MediaWorkflowStepKeys
{
    /// <summary>The step that synthesizes canonical narration audio from the ready script (TASK-MEDIA-01).</summary>
    public const string GenerateAudio = "generate-audio";

    /// <summary>The step that derives versioned scene briefs from the ready script (TASK-MEDIA-02).</summary>
    public const string GenerateSceneBriefs = "generate-scene-briefs";

    /// <summary>The step that submits each scene's RunPod render job exactly once (TASK-MEDIA-04).</summary>
    public const string SubmitSceneRenders = "submit-scene-renders";

    /// <summary>The step that polls in-flight RunPod scene render jobs without blocking (TASK-MEDIA-05/06).</summary>
    public const string PollSceneRenders = "poll-scene-renders";

    /// <summary>The step that assembles completed scene clips and narration into the final video (TASK-MEDIA-08).</summary>
    public const string AssembleVideo = "assemble-video";

    /// <summary>The step that validates the assembled final video against DISC-02's thresholds (TASK-MEDIA-09).</summary>
    public const string ValidateVideo = "validate-video";
}
