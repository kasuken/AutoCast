namespace AutoCast.Application.Workflow;

/// <summary>
/// Signals that a workflow step cannot be retried right now: it is not the production's current
/// failed step, it is not marked retryable, or it belongs to a different workflow execution
/// (EPIC-WF TASK-WF-07). Distinct from <see cref="AutoCast.Application.Abstractions.ConcurrencyConflictException"/>,
/// which signals that another actor already changed the production since it was loaded; callers
/// should surface these two outcomes differently (for example, "this step can no longer be
/// retried" versus "someone else already acted on this - refresh and try again").
/// </summary>
public sealed class WorkflowStepNotRetryableException : Exception
{
    /// <summary>
    /// Creates a <see cref="WorkflowStepNotRetryableException"/>.
    /// </summary>
    /// <param name="message">A secret-free description of why the step cannot be retried.</param>
    public WorkflowStepNotRetryableException(string message)
        : base(message)
    {
    }
}
