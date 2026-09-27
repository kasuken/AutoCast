namespace AutoCast.Application.Workflow;

/// <summary>
/// The outcome of successfully running a workflow stage's effect.
/// </summary>
/// <param name="OutputAssetId">
/// The production-owned asset produced by the stage, or <see langword="null"/> when the stage
/// produces no asset (e.g. a validation-only or coordination stage).
/// </param>
/// <param name="PausedForApproval">
/// <see langword="true"/> when this stage's handler already paused the dispatched step for a
/// pending approval (TASK-APPROVAL-01, via <see cref="StageApprovalGate"/>) rather than finishing
/// it - the step's <see cref="Domain.Enums.WorkflowStepStatus"/> is already
/// <see cref="Domain.Enums.WorkflowStepStatus.WaitingForApproval"/> when this is set, so
/// <see cref="WorkflowStepExecutor"/> must not additionally call
/// <see cref="Domain.Productions.Production.CompleteWorkflowStep"/> for it. Always
/// <see langword="false"/> for a stage that is not a configured gate checkpoint, which behaves
/// exactly as it did before this flag existed.
/// </param>
public sealed record WorkflowStageEffectResult(Guid? OutputAssetId, bool PausedForApproval = false);
