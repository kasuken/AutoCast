namespace AutoCast.Application.Workflow;

/// <summary>
/// Schedules a delayed redispatch of a previously failed, retryable workflow-step attempt, once
/// <see cref="WorkflowRetryPolicy"/> has decided a retry should happen (EPIC-WF TASK-WF-05; see
/// docs/DEVELOPMENT.md "Workflow runtime" and GitHub issue #28, DISC-08).
/// </summary>
/// <remarks>
/// Implementations must use durable scheduling (e.g. a Hangfire delayed job backed by the same
/// PostgreSQL storage as the rest of the application) so a scheduled retry survives an application
/// restart during the backoff delay, matching the durability guarantee already provided for
/// immediate dispatch by <see cref="IWorkflowStepDispatcher"/>.
/// </remarks>
public interface IWorkflowRetryScheduler
{
    /// <summary>
    /// Schedules <see cref="IWorkflowRetryProcessor.ProcessRetryAsync"/> to run for
    /// <paramref name="request"/> after <paramref name="delay"/> elapses.
    /// </summary>
    /// <param name="request">The failed step attempt to retry.</param>
    /// <param name="delay">The non-negative delay before the retry should run.</param>
    /// <param name="cancellationToken">A token to cancel the scheduling call itself (not the eventual retry).</param>
    Task ScheduleRetryAsync(WorkflowRetryRequest request, TimeSpan delay, CancellationToken cancellationToken);
}
