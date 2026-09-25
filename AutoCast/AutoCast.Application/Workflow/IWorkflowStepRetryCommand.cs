using AutoCast.Domain.Productions;

namespace AutoCast.Application.Workflow;

/// <summary>
/// Retries a failed, retryable workflow step on behalf of an authorized actor (typically a user
/// clicking "Retry" in the production detail UI), persisting the retry via the domain and
/// re-dispatching the new attempt so the Hangfire orchestrator does not need to separately notice
/// the retry (EPIC-WF TASK-WF-07).
/// </summary>
public interface IWorkflowStepRetryCommand
{
    /// <summary>
    /// Retries the given failed workflow step.
    /// </summary>
    /// <param name="productionId">The production that owns the failed step.</param>
    /// <param name="workflowExecutionId">The workflow execution that owns the failed step.</param>
    /// <param name="stepId">The failed workflow-step attempt to retry.</param>
    /// <param name="actorUserId">The identifier of the user requesting the retry.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The newly running workflow-step attempt.</returns>
    /// <exception cref="InvalidOperationException">The production was not found.</exception>
    /// <exception cref="UnauthorizedAccessException">
    /// <paramref name="actorUserId"/> does not own the channel that owns the production.
    /// </exception>
    /// <exception cref="WorkflowStepNotRetryableException">
    /// The given step is not the production's current failed, retryable step - for example, it was
    /// already retried by a previous request, it is not failed, it is not marked retryable, or it
    /// belongs to a different workflow execution.
    /// </exception>
    /// <exception cref="Abstractions.ConcurrencyConflictException">
    /// A concurrent writer already retried, cancelled, or otherwise changed the production since it
    /// was loaded; the caller should treat this distinctly from
    /// <see cref="WorkflowStepNotRetryableException"/> (for example, "someone else already acted on
    /// this - refresh and try again" rather than "this step cannot be retried").
    /// </exception>
    Task<WorkflowStep> ExecuteAsync(
        Guid productionId,
        Guid workflowExecutionId,
        Guid stepId,
        string actorUserId,
        CancellationToken cancellationToken);
}
