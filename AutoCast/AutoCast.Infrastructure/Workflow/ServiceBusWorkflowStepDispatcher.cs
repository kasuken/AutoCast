using System.Text.Json;
using Azure.Messaging.ServiceBus;
using AutoCast.Application.Workflow;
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

        var body = JsonSerializer.SerializeToUtf8Bytes(message);
        var sbMessage = new ServiceBusMessage(body)
        {
            MessageId = message.IdempotencyKey,
            ContentType = "application/json",
            Subject = message.StepKey
        };
        sbMessage.ApplicationProperties[SchemaVersionPropertyName] = message.SchemaVersion;

        await _sender.SendMessageAsync(sbMessage, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync() => await _sender.DisposeAsync().ConfigureAwait(false);
}
