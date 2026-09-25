namespace AutoCast.Application.Workflow;

/// <summary>
/// Executes a single dispatched workflow-step attempt and persists its outcome. This is the seam
/// that <see cref="WorkflowStepDispatchMessage"/> consumers (the Service Bus or in-process dispatch
/// processors) call into.
/// </summary>
/// <remarks>
/// Implementations must be idempotent: dispatch transports may redeliver a message at least once,
/// so an implementation must check the persisted step state before acting and treat a message
/// whose attempt has already reached a terminal status as a no-op rather than re-running the
/// stage's effect (TASK-WF-04). A normal return means the message was fully processed (whether the
/// underlying stage succeeded or was recorded as terminally failed) and the dispatch transport
/// should acknowledge/complete the message. Throwing <see cref="WorkflowStepDispatchException"/>
/// signals a message-processing failure distinct from a stage outcome, and its
/// <see cref="WorkflowStepDispatchException.IsPermanent"/> flag tells the dispatch processor
/// whether to abandon the message for redelivery or dead-letter it immediately.
/// </remarks>
public interface IWorkflowStepExecutor
{
    /// <summary>
    /// Executes the workflow-step attempt described by <paramref name="message"/>.
    /// </summary>
    /// <param name="message">The dispatched step attempt to execute.</param>
    /// <param name="cancellationToken">
    /// A token observed cooperatively so that a workflow cancellation request (TASK-WF-06) can
    /// interrupt an in-flight stage call rather than leaving it orphaned.
    /// </param>
    Task ExecuteAsync(WorkflowStepDispatchMessage message, CancellationToken cancellationToken);
}
