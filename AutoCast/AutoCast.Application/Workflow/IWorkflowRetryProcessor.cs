namespace AutoCast.Application.Workflow;

/// <summary>
/// Starts the next attempt of a previously failed, retryable workflow step and redispatches it,
/// invoked once a scheduled backoff delay from <see cref="IWorkflowRetryScheduler"/> elapses
/// (EPIC-WF TASK-WF-05; see docs/DEVELOPMENT.md "Workflow runtime" and GitHub issue #28, DISC-08).
/// </summary>
/// <remarks>
/// This is the disconnected entry point of a background job: it runs after a delay, possibly in a
/// different process instance than the one that scheduled it, so there is no meaningful caller
/// <see cref="CancellationToken"/> to propagate (the job scheduler, e.g. Hangfire, does not carry
/// one across the delay, and job arguments must remain safely serializable for durable storage -
/// see <see cref="WorkflowRetryRequest"/>'s remarks). Implementations use an internal
/// <see cref="CancellationToken.None"/> for their own I/O and treat a stale or already-superseded
/// request (e.g. the production was cancelled, or the failed step was already retried by another
/// delivery) as a no-op rather than an error.
/// </remarks>
public interface IWorkflowRetryProcessor
{
    /// <summary>
    /// Starts and redispatches the next attempt described by <paramref name="request"/>, or does
    /// nothing if the request no longer describes an actionable retryable failure.
    /// </summary>
    /// <param name="request">The failed step attempt to retry.</param>
    Task ProcessRetryAsync(WorkflowRetryRequest request);
}
