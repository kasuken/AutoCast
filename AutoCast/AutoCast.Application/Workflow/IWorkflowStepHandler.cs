using AutoCast.Providers.Common;

namespace AutoCast.Application.Workflow;

/// <summary>
/// A single pipeline stage's real implementation of <see cref="IWorkflowStageEffect"/>, keyed by the
/// stable <see cref="WorkflowStepDispatchMessage.StepKey"/> it handles (e.g. <c>"research-topic"</c>,
/// <c>"generate-script"</c>, <c>"review-script"</c>). <see cref="WorkflowStepHandlerDispatchEffect"/>
/// is the single <see cref="IWorkflowStageEffect"/> actually registered with the workflow runtime
/// (EPIC-WF); it routes each dispatched message to the one <see cref="IWorkflowStepHandler"/> whose
/// <see cref="StepKey"/> matches, so each content-pipeline job (EPIC-CONTENT) can be implemented,
/// tested, and registered as its own independent class rather than one growing placeholder.
/// </summary>
/// <remarks>
/// A handler is expected to load the <c>Production</c> that owns the dispatched step itself (via
/// <c>IWorkflowExecutionRepository</c>), mutate it with its stage-specific domain writes, and return
/// a <see cref="ProviderOutcome{TValue}"/> - it must not call
/// <c>Production.CompleteWorkflowStep</c>/<c>Production.FailWorkflowStep</c> or
/// <c>IWorkflowExecutionRepository.SaveChangesAsync</c> itself: <see cref="WorkflowStepExecutor"/>
/// does both, in a single save, immediately after the effect returns, so a handler's writes and the
/// step's own completion/failure land in one transaction.
/// </remarks>
public interface IWorkflowStepHandler
{
    /// <summary>The workflow-step key this handler runs for.</summary>
    string StepKey { get; }

    /// <summary>
    /// Runs this handler's stage-specific work for the given dispatched step attempt.
    /// </summary>
    /// <param name="message">The dispatched step attempt to run; <see cref="WorkflowStepDispatchMessage.StepKey"/> equals <see cref="StepKey"/>.</param>
    /// <param name="cancellationToken">A token observed cooperatively so a workflow cancellation can interrupt an in-flight call.</param>
    /// <returns>A successful outcome carrying the stage's result, or a failed outcome describing why the stage did not complete.</returns>
    Task<ProviderOutcome<WorkflowStageEffectResult>> RunAsync(
        WorkflowStepDispatchMessage message,
        CancellationToken cancellationToken);
}
