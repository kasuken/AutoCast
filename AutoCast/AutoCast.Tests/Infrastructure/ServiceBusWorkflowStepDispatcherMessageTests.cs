using System.Diagnostics;
using AutoCast.Application.Workflow;
using AutoCast.Application.Workflow.Diagnostics;
using AutoCast.Infrastructure.Workflow;
using AutoCast.Tests.Application;

namespace AutoCast.Tests.Infrastructure;

/// <summary>
/// Unit tests for <see cref="ServiceBusWorkflowStepDispatcher.CreateMessage"/> (TASK-OBS-02): the
/// W3C trace context of the dispatch activity is stamped onto the outbound message's application
/// properties (so <see cref="ServiceBusWorkflowStepDispatchProcessor"/> can resume the same trace on
/// the consuming side) without needing a live <see cref="Azure.Messaging.ServiceBus.ServiceBusClient"/>.
/// No secret or payload content is ever placed in application properties - only the opaque trace
/// identifiers and the pre-existing schema-version marker.
/// </summary>
public sealed class ServiceBusWorkflowStepDispatcherMessageTests
{
    private static readonly Guid ProductionId = Guid.NewGuid();
    private static readonly Guid WorkflowExecutionId = Guid.NewGuid();
    private static readonly DateTimeOffset DispatchedAtUtc = DateTimeOffset.UtcNow;

    [Fact]
    public void CreateMessage_stamps_the_activity_s_traceparent_onto_application_properties()
    {
        using var listener = WorkflowTelemetryTests.ListenToWorkflowActivitySource();
        using var activity = WorkflowTelemetry.StartStepActivity(
            WorkflowTelemetry.ActivityNames.Dispatch,
            ProductionId,
            WorkflowExecutionId,
            kind: ActivityKind.Producer);
        Assert.NotNull(activity);

        var message = CreateDispatchMessage();

        var sbMessage = ServiceBusWorkflowStepDispatcher.CreateMessage(message, activity);

        Assert.Equal(activity.Id, sbMessage.ApplicationProperties[WorkflowTraceContext.TraceParentPropertyName]);
        Assert.Equal(message.IdempotencyKey, sbMessage.MessageId);
        Assert.Equal(message.SchemaVersion, sbMessage.ApplicationProperties[ServiceBusWorkflowStepDispatcher.SchemaVersionPropertyName]);
    }

    [Fact]
    public void CreateMessage_extracted_context_round_trips_to_the_same_trace_as_the_dispatch_activity()
    {
        using var listener = WorkflowTelemetryTests.ListenToWorkflowActivitySource();
        using var activity = WorkflowTelemetry.StartStepActivity(
            WorkflowTelemetry.ActivityNames.Dispatch,
            ProductionId,
            WorkflowExecutionId,
            kind: ActivityKind.Producer);
        Assert.NotNull(activity);

        var message = CreateDispatchMessage();
        var sbMessage = ServiceBusWorkflowStepDispatcher.CreateMessage(message, activity);

        // Mirrors what the consumer side does with a real ServiceBusReceivedMessage's (read-only)
        // ApplicationProperties.
        var extracted = WorkflowTraceContext.TryExtract(
            (IReadOnlyDictionary<string, object>)sbMessage.ApplicationProperties);

        Assert.NotNull(extracted);
        Assert.Equal(activity.TraceId, extracted.Value.TraceId);
        Assert.Equal(activity.SpanId, extracted.Value.SpanId);
    }

    [Fact]
    public void CreateMessage_stamps_no_trace_properties_when_no_activity_is_provided()
    {
        var message = CreateDispatchMessage();

        var sbMessage = ServiceBusWorkflowStepDispatcher.CreateMessage(message, activity: null);

        Assert.False(sbMessage.ApplicationProperties.ContainsKey(WorkflowTraceContext.TraceParentPropertyName));
        Assert.False(sbMessage.ApplicationProperties.ContainsKey(WorkflowTraceContext.TraceStatePropertyName));
    }

    private static WorkflowStepDispatchMessage CreateDispatchMessage() =>
        WorkflowStepDispatchMessage.Create(
            ProductionId, WorkflowExecutionId, Guid.NewGuid(), "generate-script", attemptNumber: 1,
            inputAssetId: null, DispatchedAtUtc);
}
