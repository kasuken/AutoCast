namespace AutoCast.Application.Workflow;

/// <summary>
/// The outcome of successfully running a workflow stage's effect.
/// </summary>
/// <param name="OutputAssetId">
/// The production-owned asset produced by the stage, or <see langword="null"/> when the stage
/// produces no asset (e.g. a validation-only or coordination stage).
/// </param>
public sealed record WorkflowStageEffectResult(Guid? OutputAssetId);
