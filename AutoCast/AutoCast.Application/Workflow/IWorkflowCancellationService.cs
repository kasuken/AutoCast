namespace AutoCast.Application.Workflow;

/// <summary>
/// Requests cancellation of an in-progress workflow execution: persists the cancellation and
/// propagates it to any in-flight stage effect so a running provider call is interrupted
/// cooperatively rather than left orphaned (EPIC-WF TASK-WF-06; see docs/DEVELOPMENT.md
/// "Workflow runtime" and GitHub issue #28, DISC-08).
/// </summary>
public interface IWorkflowCancellationService
{
    /// <summary>
    /// Requests cancellation of the given workflow execution.
    /// </summary>
    /// <param name="workflowExecutionId">The workflow execution to cancel.</param>
    /// <param name="cancellationToken">A token to cancel the request itself (not the workflow).</param>
    /// <returns>A task that completes once the cancellation has been durably persisted and signalled.</returns>
    Task RequestCancellationAsync(Guid workflowExecutionId, CancellationToken cancellationToken);
}
