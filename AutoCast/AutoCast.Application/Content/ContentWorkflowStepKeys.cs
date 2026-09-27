namespace AutoCast.Application.Content;

/// <summary>
/// The stable <c>WorkflowStepDispatchMessage.StepKey</c> values used by the content-generation
/// pipeline stages (EPIC-CONTENT), matching the keys already exercised by
/// <c>AutoCast.Tests.Domain.ProductionDomainTests</c> (EPIC-STATE/EPIC-WF).
/// </summary>
public static class ContentWorkflowStepKeys
{
    /// <summary>The step that researches an accepted topic and produces a <c>ResearchDocument</c> (TASK-CONTENT-02).</summary>
    public const string ResearchTopic = "research-topic";

    /// <summary>The step that drafts a new <c>Script</c> version from research and channel strategy (TASK-CONTENT-04).</summary>
    public const string GenerateScript = "generate-script";

    /// <summary>The step that performs the second-pass quality review of the current script version (TASK-CONTENT-05).</summary>
    public const string ReviewScript = "review-script";
}
