using AutoCast.Providers.Common;

namespace AutoCast.Application.Workflow;

/// <summary>
/// Runs the stage-specific work (the actual provider call) for a single dispatched workflow-step
/// attempt, decoupled from the idempotency and persistence guard performed by
/// <see cref="WorkflowStepExecutor"/>.
/// </summary>
/// <remarks>
/// This is the seam later content/media epics use to plug in real per-stage provider calls (script
/// generation, rendering, thumbnail creation, and so on). EPIC-WF itself ships only a placeholder
/// implementation that always succeeds, since building real stage logic is out of scope for the
/// workflow runtime (see docs/DEVELOPMENT.md "Workflow runtime" and GitHub issue #28, DISC-08).
/// </remarks>
public interface IWorkflowStageEffect
{
    /// <summary>
    /// Runs the stage effect for the given dispatched step attempt.
    /// </summary>
    /// <param name="message">The dispatched step attempt to run.</param>
    /// <param name="cancellationToken">
    /// A token observed cooperatively so an in-flight call can be interrupted by a workflow
    /// cancellation request rather than left orphaned.
    /// </param>
    /// <returns>
    /// A successful <see cref="ProviderOutcome{TValue}"/> carrying the stage's
    /// <see cref="WorkflowStageEffectResult"/>, or a failed outcome describing why the stage did
    /// not complete.
    /// </returns>
    Task<ProviderOutcome<WorkflowStageEffectResult>> RunAsync(
        WorkflowStepDispatchMessage message,
        CancellationToken cancellationToken);
}
