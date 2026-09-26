using System.Diagnostics;
using System.Text.Json;
using Azure.Messaging.ServiceBus;
using AutoCast.Application.Workflow;
using AutoCast.Application.Workflow.Diagnostics;
using AutoCast.Infrastructure.Configuration;
using Microsoft.Extensions.Options;

namespace AutoCast.Infrastructure.Workflow;

/// <summary>
/// Dispatches workflow-step execution requests to an Azure Service Bus queue. Registered only
/// when <see cref="ServiceBusOptions.IsConfigured"/> is <see langword="true"/>; otherwise
/// <see cref="InProcessWorkflowStepDispatcher"/> is used instead (see
/// <c>ServiceBusServiceCollectionExtensions</c>).
/// </summary>
public sealed class ServiceBusWorkflowStepDispatcher : IWorkflowStepDispatcher, IAsyncDisposable
{
    /// <summary>The application property key carrying the message's <see cref="WorkflowStepDispatchMessage.SchemaVersion"/>.</summary>
    public const string SchemaVersionPropertyName = "SchemaVersion";

    private readonly ServiceBusSender _sender;

    /// <summary>
    /// Creates a <see cref="ServiceBusWorkflowStepDispatcher"/> using the shared
    /// <paramref name="client"/> to create a sender for the configured queue.
    /// </summary>
    /// <param name="client">The shared Service Bus client (per Azure SDK guidance, one client is reused across senders/processors).</param>
    /// <param name="options">The validated Service Bus options.</param>
    public ServiceBusWorkflowStepDispatcher(ServiceBusClient client, IOptions<ServiceBusOptions> options)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(options);

        _sender = client.CreateSender(options.Value.QueueName);
    }

    /// <inheritdoc />
    public async Task DispatchAsync(WorkflowStepDispatchMessage message, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(message);

        // A Producer-kind activity for the hand-off itself (TASK-OBS-02); its W3C trace context is
        // stamped onto the message's application properties below so
        // ServiceBusWorkflowStepDispatchProcessor can resume the same trace on the consuming side.
        using var activity = WorkflowTelemetry.StartStepActivity(
            WorkflowTelemetry.ActivityNames.Dispatch,
            message.ProductionId,
            message.WorkflowExecutionId,
            message.WorkflowStepId,
            message.StepKey,
            message.AttemptNumber,
            ActivityKind.Producer);

        var sbMessage = CreateMessage(message, activity);

        await _sender.SendMessageAsync(sbMessage, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Builds the outbound <see cref="ServiceBusMessage"/> for <paramref name="message"/>, stamping
    /// <paramref name="activity"/>'s W3C trace context onto its application properties. Exposed as a
    /// testable static method (rather than only reachable through <see cref="DispatchAsync"/>) so
    /// the trace-context stamping can be verified without a live <see cref="ServiceBusClient"/>.
    /// </summary>
    /// <param name="message">The step attempt to serialize as the message body.</param>
    /// <param name="activity">The dispatch activity whose trace context should be propagated, if any.</param>
    /// <returns>The Service Bus message ready to send.</returns>
    public static ServiceBusMessage CreateMessage(WorkflowStepDispatchMessage message, Activity? activity)
    {
        ArgumentNullException.ThrowIfNull(message);

        var body = JsonSerializer.SerializeToUtf8Bytes(message);
        var sbMessage = new ServiceBusMessage(body)
        {
            MessageId = message.IdempotencyKey,
            ContentType = "application/json",
            Subject = message.StepKey
        };
        sbMessage.ApplicationProperties[SchemaVersionPropertyName] = message.SchemaVersion;
        WorkflowTraceContext.Stamp(sbMessage.ApplicationProperties, activity);

        return sbMessage;
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync() => await _sender.DisposeAsync().ConfigureAwait(false);
}
