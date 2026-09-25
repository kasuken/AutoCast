using AutoCast.Application.Workflow;
using AutoCast.Providers.Common;

namespace AutoCast.Tests.Support.Fakes;

/// <summary>
/// A deterministic, in-memory <see cref="IWorkflowStageEffect"/> test double that records every
/// invocation and returns a single configurable <see cref="Outcome"/> for every call, used to test
/// <see cref="WorkflowStepExecutor"/>'s idempotency guard and outcome persistence without depending
/// on a real provider call.
/// </summary>
public sealed class FakeWorkflowStageEffect : IWorkflowStageEffect
{
    private readonly object _sync = new();
    private readonly List<WorkflowStepDispatchMessage> _invocations = [];

    /// <summary>The outcome returned for every call; defaults to a successful outcome with no output asset.</summary>
    public ProviderOutcome<WorkflowStageEffectResult> Outcome { get; set; } =
        ProviderOutcome<WorkflowStageEffectResult>.Success(new WorkflowStageEffectResult(null));

    /// <summary>A snapshot of every message passed to <see cref="RunAsync"/>, in call order.</summary>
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
    public Task<ProviderOutcome<WorkflowStageEffectResult>> RunAsync(
        WorkflowStepDispatchMessage message,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(message);

        lock (_sync)
        {
            _invocations.Add(message);
        }

        return Task.FromResult(Outcome);
    }
}
