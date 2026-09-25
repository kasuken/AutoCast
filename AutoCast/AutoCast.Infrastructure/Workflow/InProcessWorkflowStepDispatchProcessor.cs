using AutoCast.Application.Workflow;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace AutoCast.Infrastructure.Workflow;

/// <summary>
/// A hosted background service that consumes deliveries from an
/// <see cref="InProcessWorkflowStepDispatchQueue"/> and executes them via
/// <see cref="IWorkflowStepExecutor"/>, applying the same complete-on-success,
/// abandon-on-transient-failure, and dead-letter-on-permanent-failure semantics as
/// <c>ServiceBusWorkflowStepDispatchProcessor</c>. Registered when no Service Bus is configured
/// (see <see cref="Configuration.ServiceBusOptions.IsConfigured"/>).
/// </summary>
public sealed class InProcessWorkflowStepDispatchProcessor : BackgroundService
{
    private readonly InProcessWorkflowStepDispatchQueue _queue;
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<InProcessWorkflowStepDispatchProcessor> _logger;

    /// <summary>
    /// Creates an <see cref="InProcessWorkflowStepDispatchProcessor"/>.
    /// </summary>
    /// <param name="queue">The in-process queue shared with the matching dispatcher.</param>
    /// <param name="scopeFactory">
    /// The factory used to create a fresh DI scope per delivered message, so a scoped
    /// <see cref="IWorkflowStepExecutor"/> (which depends on the scoped, per-request database
    /// context) can be resolved safely from this singleton hosted service.
    /// </param>
    /// <param name="logger">The logger used for processing diagnostics.</param>
    public InProcessWorkflowStepDispatchProcessor(
        InProcessWorkflowStepDispatchQueue queue,
        IServiceScopeFactory scopeFactory,
        ILogger<InProcessWorkflowStepDispatchProcessor> logger)
    {
        ArgumentNullException.ThrowIfNull(queue);
        ArgumentNullException.ThrowIfNull(scopeFactory);
        ArgumentNullException.ThrowIfNull(logger);

        _queue = queue;
        _scopeFactory = scopeFactory;
        _logger = logger;
    }

    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (var delivery in _queue.Reader.ReadAllAsync(stoppingToken).ConfigureAwait(false))
        {
            await ProcessDeliveryAsync(delivery, stoppingToken).ConfigureAwait(false);
        }
    }

    private async Task ProcessDeliveryAsync(InProcessWorkflowStepDelivery delivery, CancellationToken cancellationToken)
    {
        try
        {
            await using var scope = _scopeFactory.CreateAsyncScope();
            var executor = scope.ServiceProvider.GetRequiredService<IWorkflowStepExecutor>();

            await executor.ExecuteAsync(delivery.Message, cancellationToken).ConfigureAwait(false);
        }
        catch (WorkflowStepDispatchException ex) when (ex.IsPermanent)
        {
            _logger.LogError(
                ex,
                "Workflow step dispatch message with idempotency key {IdempotencyKey} failed permanently and was dead-lettered.",
                delivery.Message.IdempotencyKey);
            _queue.DeadLetter(delivery);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // The host is shutting down; let the delivery drop without treating shutdown as a processing failure.
        }
        catch (Exception ex)
        {
            _logger.LogWarning(
                ex,
                "Workflow step dispatch message with idempotency key {IdempotencyKey} failed and was abandoned for redelivery.",
                delivery.Message.IdempotencyKey);
            _queue.Abandon(delivery);
        }
    }
}
