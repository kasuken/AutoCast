using System.Diagnostics;
using System.Text.Json;
using Azure.Messaging.ServiceBus;
using AutoCast.Application.Workflow;
using AutoCast.Application.Workflow.Diagnostics;
using AutoCast.Infrastructure.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace AutoCast.Infrastructure.Workflow;

/// <summary>
/// A hosted service that consumes <see cref="WorkflowStepDispatchMessage"/> messages from the
/// configured Azure Service Bus queue and executes them via <see cref="IWorkflowStepExecutor"/>,
/// applying complete-on-success, abandon-on-transient-failure, and dead-letter-on-permanent-failure
/// semantics. Registered only when <see cref="ServiceBusOptions.IsConfigured"/> is
/// <see langword="true"/>; otherwise <see cref="InProcessWorkflowStepDispatchProcessor"/> plays the
/// equivalent role against the in-process fallback transport.
/// </summary>
public sealed class ServiceBusWorkflowStepDispatchProcessor : IHostedService, IAsyncDisposable
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<ServiceBusWorkflowStepDispatchProcessor> _logger;
    private readonly ServiceBusProcessor _processor;

    /// <summary>
    /// Creates a <see cref="ServiceBusWorkflowStepDispatchProcessor"/>.
    /// </summary>
    /// <param name="client">The shared Service Bus client used to create the underlying processor.</param>
    /// <param name="scopeFactory">
    /// The factory used to create a fresh DI scope per received message, so a scoped
    /// <see cref="IWorkflowStepExecutor"/> (which depends on the scoped, per-request database
    /// context) can be resolved safely from this singleton hosted service.
    /// </param>
    /// <param name="options">The validated Service Bus options.</param>
    /// <param name="logger">The logger used for processing diagnostics.</param>
    public ServiceBusWorkflowStepDispatchProcessor(
        ServiceBusClient client,
        IServiceScopeFactory scopeFactory,
        IOptions<ServiceBusOptions> options,
        ILogger<ServiceBusWorkflowStepDispatchProcessor> logger)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(scopeFactory);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(logger);

        _scopeFactory = scopeFactory;
        _logger = logger;

        _processor = client.CreateProcessor(options.Value.QueueName, new ServiceBusProcessorOptions
        {
            AutoCompleteMessages = false
        });

        _processor.ProcessMessageAsync += ProcessMessageAsync;
        _processor.ProcessErrorAsync += ProcessErrorAsync;
    }

    /// <inheritdoc />
    public Task StartAsync(CancellationToken cancellationToken) =>
        _processor.StartProcessingAsync(cancellationToken);

    /// <inheritdoc />
    public Task StopAsync(CancellationToken cancellationToken) =>
        _processor.StopProcessingAsync(cancellationToken);

    /// <inheritdoc />
    public async ValueTask DisposeAsync() => await _processor.DisposeAsync().ConfigureAwait(false);

    private async Task ProcessMessageAsync(ProcessMessageEventArgs args)
    {
        var receivedMessage = args.Message;
        Activity? activity = null;

        try
        {
            var dispatchMessage = JsonSerializer.Deserialize<WorkflowStepDispatchMessage>(receivedMessage.Body.ToArray())
                ?? throw new WorkflowStepDispatchException(
                    "The dispatch message body could not be deserialized.", isPermanent: true);

            // Resumes the trace the dispatcher started (TASK-OBS-02) rather than beginning an
            // unrelated one: WorkflowStepExecutor.ExecuteAsync starts its own child activity that
            // picks up Activity.Current (this Consume activity) as its parent automatically.
            var parentContext = WorkflowTraceContext.TryExtract(receivedMessage.ApplicationProperties);
            activity = WorkflowTelemetry.StartStepActivity(
                WorkflowTelemetry.ActivityNames.Consume,
                dispatchMessage.ProductionId,
                dispatchMessage.WorkflowExecutionId,
                dispatchMessage.WorkflowStepId,
                dispatchMessage.StepKey,
                dispatchMessage.AttemptNumber,
                ActivityKind.Consumer,
                parentContext);

            await using var scope = _scopeFactory.CreateAsyncScope();
            var executor = scope.ServiceProvider.GetRequiredService<IWorkflowStepExecutor>();

            await executor.ExecuteAsync(dispatchMessage, args.CancellationToken).ConfigureAwait(false);
            await args.CompleteMessageAsync(receivedMessage, args.CancellationToken).ConfigureAwait(false);
        }
        catch (WorkflowStepDispatchException ex) when (ex.IsPermanent)
        {
            activity?.SetTag(WorkflowTelemetry.Tags.Outcome, "dead-lettered");
            _logger.LogError(ex, "Workflow step dispatch message {MessageId} failed permanently and was dead-lettered.", receivedMessage.MessageId);
            await args.DeadLetterMessageAsync(receivedMessage, "permanent-failure", ex.Message, args.CancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            activity?.SetTag(WorkflowTelemetry.Tags.Outcome, "abandoned-for-redelivery");
            _logger.LogWarning(ex, "Workflow step dispatch message {MessageId} failed and was abandoned for redelivery.", receivedMessage.MessageId);
            await args.AbandonMessageAsync(receivedMessage, cancellationToken: args.CancellationToken).ConfigureAwait(false);
        }
        finally
        {
            activity?.Dispose();
        }
    }

    private Task ProcessErrorAsync(ProcessErrorEventArgs args)
    {
        _logger.LogError(args.Exception, "Service Bus workflow-step dispatch processing error in {ErrorSource}.", args.ErrorSource);
        return Task.CompletedTask;
    }
}
