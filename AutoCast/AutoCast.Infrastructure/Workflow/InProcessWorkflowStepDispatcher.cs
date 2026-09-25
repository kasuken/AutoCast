using AutoCast.Application.Workflow;
using Microsoft.Extensions.Logging;

namespace AutoCast.Infrastructure.Workflow;

/// <summary>
/// Dispatches workflow-step execution requests to an <see cref="InProcessWorkflowStepDispatchQueue"/>
/// instead of a real Azure Service Bus queue. Registered when no Service Bus connection string or
/// namespace is configured (see <see cref="Configuration.ServiceBusOptions.IsConfigured"/>), so
/// that the workflow runtime still functions end-to-end without live Azure credentials.
/// </summary>
public sealed class InProcessWorkflowStepDispatcher : IWorkflowStepDispatcher
{
    private readonly InProcessWorkflowStepDispatchQueue _queue;
    private readonly ILogger<InProcessWorkflowStepDispatcher> _logger;

    /// <summary>
    /// Creates an <see cref="InProcessWorkflowStepDispatcher"/>.
    /// </summary>
    /// <param name="queue">The in-process queue shared with the matching processor.</param>
    /// <param name="logger">The logger used to record duplicate-dispatch suppression.</param>
    public InProcessWorkflowStepDispatcher(
        InProcessWorkflowStepDispatchQueue queue,
        ILogger<InProcessWorkflowStepDispatcher> logger)
    {
        ArgumentNullException.ThrowIfNull(queue);
        ArgumentNullException.ThrowIfNull(logger);

        _queue = queue;
        _logger = logger;
    }

    /// <inheritdoc />
    public Task DispatchAsync(WorkflowStepDispatchMessage message, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(message);
        cancellationToken.ThrowIfCancellationRequested();

        if (!_queue.TryEnqueue(message))
        {
            _logger.LogDebug(
                "Duplicate dispatch of workflow step attempt with idempotency key {IdempotencyKey} was suppressed.",
                message.IdempotencyKey);
        }

        return Task.CompletedTask;
    }
}
