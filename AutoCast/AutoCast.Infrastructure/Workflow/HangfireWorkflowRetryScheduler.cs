using AutoCast.Application.Workflow;
using Hangfire;

namespace AutoCast.Infrastructure.Workflow;

/// <summary>
/// The <see cref="IWorkflowRetryScheduler"/> implementation backed by a Hangfire delayed job
/// (EPIC-WF TASK-WF-05; see docs/DEVELOPMENT.md "Workflow runtime" and GitHub issue #28, DISC-08).
/// </summary>
/// <remarks>
/// Hangfire persists the scheduled job (including its <see cref="WorkflowRetryRequest"/> argument)
/// to the same PostgreSQL storage configured in <c>AddAutoCastHangfire</c>, so a scheduled retry
/// survives an application restart during its backoff delay and is guaranteed to eventually invoke
/// <see cref="IWorkflowRetryProcessor.ProcessRetryAsync"/> - mirroring the durability already
/// provided for immediate dispatch (TASK-WF-01/02).
/// </remarks>
public sealed class HangfireWorkflowRetryScheduler : IWorkflowRetryScheduler
{
    private readonly IBackgroundJobClient _backgroundJobClient;

    /// <summary>
    /// Creates a <see cref="HangfireWorkflowRetryScheduler"/>.
    /// </summary>
    /// <param name="backgroundJobClient">The Hangfire client used to enqueue the delayed job.</param>
    public HangfireWorkflowRetryScheduler(IBackgroundJobClient backgroundJobClient)
    {
        ArgumentNullException.ThrowIfNull(backgroundJobClient);

        _backgroundJobClient = backgroundJobClient;
    }

    /// <inheritdoc />
    public Task ScheduleRetryAsync(WorkflowRetryRequest request, TimeSpan delay, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (delay < TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(delay), delay, "The delay must not be negative.");
        }

        cancellationToken.ThrowIfCancellationRequested();

        _backgroundJobClient.Schedule<IWorkflowRetryProcessor>(
            processor => processor.ProcessRetryAsync(request), delay);

        return Task.CompletedTask;
    }
}
