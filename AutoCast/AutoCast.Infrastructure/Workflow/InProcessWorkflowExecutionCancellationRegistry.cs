using System.Collections.Concurrent;
using AutoCast.Application.Workflow;

namespace AutoCast.Infrastructure.Workflow;

/// <summary>
/// The in-process, single-host <see cref="IWorkflowExecutionCancellationRegistry"/> implementation:
/// tracks one linked <see cref="CancellationTokenSource"/> per workflow execution that currently has
/// an in-flight step, using it to fan out a cancellation request to the ambient token observed by
/// the running stage effect (EPIC-WF TASK-WF-06).
/// </summary>
/// <remarks>
/// Registered as a singleton so the same instance is shared by every request scope: the web
/// request that calls <see cref="IWorkflowCancellationService"/> and the (potentially different)
/// scope executing the step's stage effect must observe the same registrations.
/// </remarks>
public sealed class InProcessWorkflowExecutionCancellationRegistry : IWorkflowExecutionCancellationRegistry
{
    private readonly ConcurrentDictionary<Guid, CancellationTokenSource> _scopes = new();

    /// <inheritdoc />
    public CancellationToken Register(Guid workflowExecutionId, CancellationToken ambientCancellationToken)
    {
        var linkedSource = CancellationTokenSource.CreateLinkedTokenSource(ambientCancellationToken);
        if (!_scopes.TryAdd(workflowExecutionId, linkedSource))
        {
            // A previous scope for this execution was never unregistered (should not happen in
            // practice, since the domain forbids two attempts of the same step running at once).
            // Dispose the stale source defensively and replace it rather than leaking it or letting
            // a cancellation request race against `TryAdd`.
            linkedSource.Dispose();
            linkedSource = CancellationTokenSource.CreateLinkedTokenSource(ambientCancellationToken);
            _scopes[workflowExecutionId] = linkedSource;
        }

        return linkedSource.Token;
    }

    /// <inheritdoc />
    public void Unregister(Guid workflowExecutionId)
    {
        if (_scopes.TryRemove(workflowExecutionId, out var linkedSource))
        {
            linkedSource.Dispose();
        }
    }

    /// <inheritdoc />
    public bool RequestCancellation(Guid workflowExecutionId)
    {
        if (!_scopes.TryGetValue(workflowExecutionId, out var linkedSource))
        {
            return false;
        }

        try
        {
            linkedSource.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // The in-flight execution finished and unregistered concurrently with this call; there
            // is nothing left to cancel.
            return false;
        }

        return true;
    }
}
