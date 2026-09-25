using AutoCast.Application.Workflow;

namespace AutoCast.Tests.Support.Fakes;

/// <summary>
/// The behavior a <see cref="FakeWorkflowStepExecutor"/> should exhibit for every call, configured
/// by tests to exercise the dispatch processors' complete/abandon/dead-letter decision paths
/// deterministically.
/// </summary>
public enum FakeWorkflowStepExecutorBehaviorMode
{
    /// <summary>Complete successfully.</summary>
    Succeed = 1,

    /// <summary>Throw a non-permanent <see cref="WorkflowStepDispatchException"/>, simulating a transient failure that should be abandoned for redelivery.</summary>
    ThrowTransient,

    /// <summary>Throw a permanent <see cref="WorkflowStepDispatchException"/>, simulating a failure that should be dead-lettered immediately.</summary>
    ThrowPermanent,

    /// <summary>Throw an unrelated exception, simulating an unexpected failure that should be abandoned (conservative default).</summary>
    ThrowUnexpected
}

/// <summary>
/// A deterministic, in-memory <see cref="IWorkflowStepExecutor"/> test double that records every
/// invocation and exhibits a single configurable <see cref="Behavior"/> for every call, used to
/// test the Service Bus and in-process dispatch processors without depending on the real
/// idempotency-guarded executor.
/// </summary>
public sealed class FakeWorkflowStepExecutor : IWorkflowStepExecutor
{
    private readonly object _sync = new();
    private readonly List<WorkflowStepDispatchMessage> _invocations = [];

    /// <summary>The behavior to exhibit for every call; defaults to <see cref="FakeWorkflowStepExecutorBehaviorMode.Succeed"/>.</summary>
    public FakeWorkflowStepExecutorBehaviorMode Behavior { get; set; } = FakeWorkflowStepExecutorBehaviorMode.Succeed;

    /// <summary>A snapshot of every message passed to <see cref="ExecuteAsync"/>, in call order.</summary>
    public IReadOnlyList<WorkflowStepDispatchMessage> Invocations
    {
        get
        {
            lock (_sync)
            {
                return _invocations.ToArray();
            }
        }
    }

    /// <inheritdoc />
    public Task ExecuteAsync(WorkflowStepDispatchMessage message, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(message);

        lock (_sync)
        {
            _invocations.Add(message);
        }

        return Behavior switch
        {
            FakeWorkflowStepExecutorBehaviorMode.Succeed => Task.CompletedTask,
            FakeWorkflowStepExecutorBehaviorMode.ThrowTransient => Task.FromException(
                new WorkflowStepDispatchException("Simulated transient dispatch failure.", isPermanent: false)),
            FakeWorkflowStepExecutorBehaviorMode.ThrowPermanent => Task.FromException(
                new WorkflowStepDispatchException("Simulated permanent dispatch failure.", isPermanent: true)),
            FakeWorkflowStepExecutorBehaviorMode.ThrowUnexpected => Task.FromException(
                new InvalidOperationException("Simulated unexpected dispatch failure.")),
            _ => throw new InvalidOperationException($"Unhandled behavior mode: {Behavior}")
        };
    }
}
