using System.Collections.Concurrent;
using AutoCast.Application.Workflow;
using AutoCast.Providers.Common;

namespace AutoCast.Tests.Support.Fakes;

/// <summary>
/// Computes the outcome for a scripted step key's Nth invocation, given the 1-based invocation
/// number for that key and the dispatch message being run.
/// </summary>
public delegate ProviderOutcome<WorkflowStageEffectResult> WorkflowStageEffectScript(
    int invocationNumber, WorkflowStepDispatchMessage message);

/// <summary>
/// An <see cref="IWorkflowStageEffect"/> test double that lets a test script a different outcome
/// per workflow-step key and per attempt (for example, "fail transiently twice, then succeed", or
/// "always fail"), while independently recording every invocation for assertions, used by the
/// EPIC-WF TASK-WF-10 end-to-end durability tests to drive a real <see cref="WorkflowStepExecutor"/>
/// through multi-attempt retry and multi-step pipeline scenarios without a live external provider.
/// </summary>
public sealed class ScriptedWorkflowStageEffect : IWorkflowStageEffect
{
    private readonly object _sync = new();
    private readonly Dictionary<string, int> _invocationCounts = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, WorkflowStageEffectScript> _scripts = new(StringComparer.Ordinal);
    private readonly List<WorkflowStepDispatchMessage> _invocations = [];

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

    /// <summary>
    /// Registers a script that computes the outcome for every invocation of the given step key.
    /// Replaces any script previously registered for the same key.
    /// </summary>
    /// <param name="stepKey">The workflow-step key the script applies to.</param>
    /// <param name="script">The function computing the outcome for each invocation of that key.</param>
    public void Script(string stepKey, WorkflowStageEffectScript script)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(stepKey);
        ArgumentNullException.ThrowIfNull(script);

        _scripts[stepKey] = script;
    }

    /// <summary>The number of times <see cref="RunAsync"/> has been invoked for the given step key so far.</summary>
    public int InvocationCountFor(string stepKey)
    {
        lock (_sync)
        {
            return _invocationCounts.GetValueOrDefault(stepKey);
        }
    }

    /// <inheritdoc />
    public Task<ProviderOutcome<WorkflowStageEffectResult>> RunAsync(
        WorkflowStepDispatchMessage message,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(message);

        int invocationNumber;
        lock (_sync)
        {
            _invocations.Add(message);
            invocationNumber = _invocationCounts.GetValueOrDefault(message.StepKey) + 1;
            _invocationCounts[message.StepKey] = invocationNumber;
        }

        var outcome = _scripts.TryGetValue(message.StepKey, out var script)
            ? script(invocationNumber, message)
            : ProviderOutcome<WorkflowStageEffectResult>.Success(new WorkflowStageEffectResult(null));
        return Task.FromResult(outcome);
    }
}
