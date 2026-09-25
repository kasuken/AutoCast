using AutoCast.Application.Workflow;
using AutoCast.Providers.Common;

namespace AutoCast.Tests.Support.Fakes;

/// <summary>
/// An <see cref="IWorkflowStageEffect"/> test double that blocks until its cancellation token is
/// cancelled, signalling <see cref="Started"/> once invoked, used to deterministically race a
/// <see cref="WorkflowStepExecutor"/>-driven cancellation request against an in-flight stage effect
/// (EPIC-WF TASK-WF-06) without depending on real timing or a real provider call.
/// </summary>
public sealed class FakeCancellableWorkflowStageEffect : IWorkflowStageEffect
{
    private readonly TaskCompletionSource _started =
        new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>
    /// Completes once <see cref="RunAsync"/> has been invoked and is blocking on cancellation - the
    /// signal a test awaits before requesting cancellation, to guarantee the race is deterministic.
    /// </summary>
    public Task Started => _started.Task;

    /// <inheritdoc />
    public async Task<ProviderOutcome<WorkflowStageEffectResult>> RunAsync(
        WorkflowStepDispatchMessage message,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(message);

        _started.TrySetResult();

        // Blocks until the caller-observed token is cancelled, simulating a long-running provider
        // call (for example, video rendering) that must be interrupted rather than awaited to
        // completion.
        await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken).ConfigureAwait(false);

        // Unreachable: Task.Delay(Timeout.InfiniteTimeSpan, ...) only ever completes by throwing
        // OperationCanceledException once the token is cancelled.
        throw new InvalidOperationException("The fake effect's cancellation token was never cancelled.");
    }
}
