namespace AutoCast.Web.Models;

/// <summary>
/// Represents the explicit state machine of an AutoCast production lifecycle.
/// Follows the state flow defined in the AutoCast specification:
/// Idea -> Researching -> ScriptDraft -> ScriptReview -> ScriptReady -> Rendering -> VideoReady -> MetadataReady -> Uploading -> Scheduled -> Published (or Failed).
/// </summary>
public enum ProductionState
{
    /// <summary>Idea stage: Topic candidate selected or generated.</summary>
    Idea = 0,

    /// <summary>Researching stage: Information retrieval, source gathering, and structured facts extraction.</summary>
    Researching = 1,

    /// <summary>ScriptDraft stage: Initial structured script generation (hook, intro, sections, cta).</summary>
    ScriptDraft = 2,

    /// <summary>ScriptReview stage: Independent AI quality pass checking factual support, repetition, and tone.</summary>
    ScriptReview = 3,

    /// <summary>ScriptReady stage: Script approved and finalized for narration and visual production.</summary>
    ScriptReady = 4,

    /// <summary>Rendering stage: Wan 2.2 RunPod video generation, audio synthesis, and scene assembly.</summary>
    Rendering = 5,

    /// <summary>VideoReady stage: Full video assembled, validated for audio/visual codecs and duration.</summary>
    VideoReady = 6,

    /// <summary>MetadataReady stage: Titles, description, tags, chapters, and thumbnail candidates generated.</summary>
    MetadataReady = 7,

    /// <summary>Uploading stage: YouTube upload underway, video ID registered, duplicate prevention verified.</summary>
    Uploading = 8,

    /// <summary>Scheduled stage: Video uploaded to YouTube with scheduled publication date set.</summary>
    Scheduled = 9,

    /// <summary>Published stage: Production is live on YouTube and enters analytics collection.</summary>
    Published = 10,

    /// <summary>Failed stage: A pipeline step failed and requires retry or intervention.</summary>
    Failed = 99
}

/// <summary>
/// Extension methods for <see cref="ProductionState"/> providing UI metadata and navigation.
/// </summary>
public static class ProductionStateExtensions
{
    /// <summary>
    /// Gets the human-friendly display label for a state.
    /// </summary>
    public static string GetDisplayName(this ProductionState state) => state switch
    {
        ProductionState.Idea => "Idea Generation",
        ProductionState.Researching => "Researching",
        ProductionState.ScriptDraft => "Script Drafting",
        ProductionState.ScriptReview => "Script Review",
        ProductionState.ScriptReady => "Script Ready",
        ProductionState.Rendering => "Rendering (Wan 2.2)",
        ProductionState.VideoReady => "Video Ready",
        ProductionState.MetadataReady => "Metadata Ready",
        ProductionState.Uploading => "Uploading to YouTube",
        ProductionState.Scheduled => "Scheduled",
        ProductionState.Published => "Published",
        ProductionState.Failed => "Pipeline Failed",
        _ => state.ToString()
    };

    /// <summary>
    /// Gets the badge color name corresponding to the state.
    /// </summary>
    public static string GetBadgeColor(this ProductionState state) => state switch
    {
        ProductionState.Idea => "secondary",
        ProductionState.Researching => "info",
        ProductionState.ScriptDraft => "info",
        ProductionState.ScriptReview => "warning",
        ProductionState.ScriptReady => "primary",
        ProductionState.Rendering => "warning",
        ProductionState.VideoReady => "primary",
        ProductionState.MetadataReady => "primary",
        ProductionState.Uploading => "info",
        ProductionState.Scheduled => "tertiary",
        ProductionState.Published => "success",
        ProductionState.Failed => "error",
        _ => "default"
    };

    /// <summary>
    /// Returns true if this state is currently active in the background pipeline.
    /// </summary>
    public static bool IsActive(this ProductionState state) =>
        state is ProductionState.Researching
            or ProductionState.ScriptDraft
            or ProductionState.ScriptReview
            or ProductionState.Rendering
            or ProductionState.Uploading;

    /// <summary>
    /// Returns 0-based progress index through the 11-step pipeline.
    /// </summary>
    public static int GetStepIndex(this ProductionState state) => state switch
    {
        ProductionState.Idea => 0,
        ProductionState.Researching => 1,
        ProductionState.ScriptDraft => 2,
        ProductionState.ScriptReview => 3,
        ProductionState.ScriptReady => 4,
        ProductionState.Rendering => 5,
        ProductionState.VideoReady => 6,
        ProductionState.MetadataReady => 7,
        ProductionState.Uploading => 8,
        ProductionState.Scheduled => 9,
        ProductionState.Published => 10,
        _ => -1
    };
}
