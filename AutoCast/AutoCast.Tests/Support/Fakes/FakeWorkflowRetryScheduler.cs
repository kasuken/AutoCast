using AutoCast.Application.Workflow;

namespace AutoCast.Tests.Support.Fakes;

/// <summary>
/// A deterministic, in-memory <see cref="IWorkflowRetryScheduler"/> test double that records every
/// scheduled retry (request and delay) instead of durably scheduling it, used to test
/// <see cref="WorkflowStepExecutor"/>'s TASK-WF-05 retry-scheduling wiring without depending on a
/// real Hangfire job store.
/// </summary>
public sealed class FakeWorkflowRetryScheduler : IWorkflowRetryScheduler
{
    private readonly object _sync = new();
    private readonly List<(WorkflowRetryRequest Request, TimeSpan Delay)> _scheduledRetries = [];

    /// <summary>A snapshot of every retry scheduled via <see cref="ScheduleRetryAsync"/>, in call order.</summary>
    public IReadOnlyList<(WorkflowRetryRequest Request, TimeSpan Delay)> ScheduledRetries
    {
        get
        {
            lock (_sync)
            {
                return _scheduledRetries.ToArray();
            }
        }
    }

    /// <inheritdoc />
    public Task ScheduleRetryAsync(WorkflowRetryRequest request, TimeSpan delay, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        lock (_sync)
        {
            _scheduledRetries.Add((request, delay));
        }

        return Task.CompletedTask;
    }
}
