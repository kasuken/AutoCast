namespace AutoCast.Application.Workflow;

/// <summary>
/// Signals that a dispatched <see cref="WorkflowStepDispatchMessage"/> could not be processed as a
/// message, distinct from a normal stage-execution outcome (which is persisted via the domain
/// model and still reported to the caller as a successfully *processed* message). Dispatch
/// processors use <see cref="IsPermanent"/> to decide between abandoning the message for
/// redelivery and dead-lettering it immediately.
/// </summary>
public sealed class WorkflowStepDispatchException : Exception
{
    /// <summary>
    /// Creates a <see cref="WorkflowStepDispatchException"/>.
    /// </summary>
    /// <param name="message">A secret-free description of why message processing failed.</param>
    /// <param name="isPermanent">
    /// <see langword="true"/> when the failure will never resolve on redelivery (e.g. the message
    /// references data that no longer exists) and the message should be dead-lettered immediately;
    /// <see langword="false"/> when the failure may be transient (e.g. a database outage) and the
    /// message should be abandoned so the transport redelivers it.
    /// </param>
    /// <param name="innerException">The underlying exception, if any.</param>
    public WorkflowStepDispatchException(string message, bool isPermanent, Exception? innerException = null)
        : base(message, innerException)
    {
        IsPermanent = isPermanent;
    }

    /// <summary>
    /// Whether the failure is permanent and should be dead-lettered immediately rather than
    /// redelivered.
    /// </summary>
    public bool IsPermanent { get; }
}
