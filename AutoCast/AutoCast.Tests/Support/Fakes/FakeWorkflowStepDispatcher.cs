using AutoCast.Application.Workflow;

namespace AutoCast.Tests.Support.Fakes;

/// <summary>
/// A deterministic, in-memory <see cref="IWorkflowStepDispatcher"/> test double that records every
/// dispatched message instead of publishing it to a real transport, used to test
/// <see cref="WorkflowRetryProcessor"/>'s redispatch behavior in isolation.
/// </summary>
public sealed class FakeWorkflowStepDispatcher : IWorkflowStepDispatcher
{
    private readonly object _sync = new();
    private readonly List<WorkflowStepDispatchMessage> _dispatched = [];

    /// <summary>A snapshot of every message passed to <see cref="DispatchAsync"/>, in call order.</summary>
    public IReadOnlyList<WorkflowStepDispatchMessage> Dispatched
    {
        get
        {
            lock (_sync)
            {
                return _dispatched.ToArray();
            }
        }
    }

    /// <inheritdoc />
    public Task DispatchAsync(WorkflowStepDispatchMessage message, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(message);

        lock (_sync)
        {
            _dispatched.Add(message);
        }

        return Task.CompletedTask;
    }
}
