namespace AutoCast.Application.Workflow;

/// <summary>
/// Dispatches a workflow-step execution request to the out-of-process execution transport
/// (Azure Service Bus in hosted environments, or an in-process fallback when no Service Bus is
/// configured), decoupling the caller (Hangfire orchestration) from the possibly slow,
/// external-API-bound work of actually executing the step.
/// </summary>
public interface IWorkflowStepDispatcher
{
    /// <summary>
    /// Dispatches the given workflow-step message for asynchronous execution.
    /// </summary>
    /// <param name="message">The step attempt to dispatch.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    Task DispatchAsync(WorkflowStepDispatchMessage message, CancellationToken cancellationToken);
}
