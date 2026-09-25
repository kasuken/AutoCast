namespace AutoCast.Application.Workflow;

/// <summary>
/// Coordinates cooperative cancellation between <see cref="IWorkflowCancellationService"/> (which
/// records a cancellation request) and <see cref="WorkflowStepExecutor"/> (which runs the in-flight
/// stage effect that must observe it) for a workflow execution's currently running step
/// (EPIC-WF TASK-WF-06; see docs/DEVELOPMENT.md "Workflow runtime" and GitHub issue #28, DISC-08).
/// </summary>
/// <remarks>
/// This registry is a purely in-process signalling mechanism: it does not itself persist anything.
/// The authoritative cancellation state always lives in the database (via
/// <see cref="IWorkflowCancellationService"/>), and this registry only lets an in-flight call in
/// *this* process observe that request promptly instead of running to completion unaware of it. A
/// deployment that runs step execution across multiple processes would additionally need a
/// cross-process signal (for example, polling persisted status or a Service Bus message); for this
/// single-process MVP topology, the in-process signal is sufficient.
/// </remarks>
public interface IWorkflowExecutionCancellationRegistry
{
    /// <summary>
    /// Registers a cancellation scope for the workflow execution's currently executing step,
    /// combining the caller's ambient token with any pending or future cancellation request for
    /// that execution.
    /// </summary>
    /// <param name="workflowExecutionId">The workflow execution whose in-flight step is starting.</param>
    /// <param name="ambientCancellationToken">
    /// The token already governing the call (for example, the dispatch transport's message-processing
    /// token), which continues to be observed alongside the workflow-specific cancellation signal.
    /// </param>
    /// <returns>
    /// The linked token the stage effect should observe; it is cancelled either when
    /// <paramref name="ambientCancellationToken"/> is cancelled or when
    /// <see cref="RequestCancellation"/> is called for the same execution.
    /// </returns>
    CancellationToken Register(Guid workflowExecutionId, CancellationToken ambientCancellationToken);

    /// <summary>
    /// Releases the cancellation scope registered for the execution. Must be called once the
    /// in-flight step execution finishes, regardless of outcome, to avoid leaking the registration.
    /// </summary>
    /// <param name="workflowExecutionId">The workflow execution whose scope should be released.</param>
    void Unregister(Guid workflowExecutionId);

    /// <summary>
    /// Requests cancellation of any in-flight step execution currently registered for the given
    /// workflow execution.
    /// </summary>
    /// <param name="workflowExecutionId">The workflow execution to cancel.</param>
    /// <returns>
    /// <see langword="true"/> if an in-flight registration was found and signalled;
    /// <see langword="false"/> if nothing was registered (for example, the step was only queued for
    /// dispatch and had not yet reached <see cref="WorkflowStepExecutor"/>).
    /// </returns>
    bool RequestCancellation(Guid workflowExecutionId);
}
