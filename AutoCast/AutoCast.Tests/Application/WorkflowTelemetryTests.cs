using System.Diagnostics;
using AutoCast.Application.Workflow.Diagnostics;

namespace AutoCast.Tests.Application;

/// <summary>
/// Unit tests for <see cref="WorkflowTelemetry.StartStepActivity"/> (TASK-OBS-02): the activity is
/// tagged with the safe correlation identifiers callers provide, optional identifiers are omitted
/// rather than tagged as empty/default, and an explicit parent context is honored so a trace can be
/// resumed across a transport boundary.
/// </summary>
public sealed class WorkflowTelemetryTests
{
    [Fact]
    public void StartStepActivity_tags_every_provided_correlation_identifier()
    {
        using var listener = ListenToWorkflowActivitySource();

        var productionId = Guid.NewGuid();
        var executionId = Guid.NewGuid();
        var stepId = Guid.NewGuid();

        using var activity = WorkflowTelemetry.StartStepActivity(
            WorkflowTelemetry.ActivityNames.Execute,
            productionId,
            executionId,
            stepId,
            "generate-script",
            attemptNumber: 2);

        Assert.NotNull(activity);
        Assert.Equal(WorkflowTelemetry.ActivityNames.Execute, activity.OperationName);
        Assert.Equal(productionId, activity.GetTagItem(WorkflowTelemetry.Tags.ProductionId));
        Assert.Equal(executionId, activity.GetTagItem(WorkflowTelemetry.Tags.WorkflowExecutionId));
        Assert.Equal(stepId, activity.GetTagItem(WorkflowTelemetry.Tags.WorkflowStepId));
        Assert.Equal("generate-script", activity.GetTagItem(WorkflowTelemetry.Tags.WorkflowStepKey));
        Assert.Equal(2, activity.GetTagItem(WorkflowTelemetry.Tags.AttemptNumber));
    }

    [Fact]
    public void StartStepActivity_omits_tags_for_identifiers_that_are_not_yet_known()
    {
        using var listener = ListenToWorkflowActivitySource();

        using var activity = WorkflowTelemetry.StartStepActivity(
            WorkflowTelemetry.ActivityNames.Retry, Guid.NewGuid(), Guid.NewGuid());

        Assert.NotNull(activity);
        Assert.Null(activity.GetTagItem(WorkflowTelemetry.Tags.WorkflowStepId));
        Assert.Null(activity.GetTagItem(WorkflowTelemetry.Tags.WorkflowStepKey));
        Assert.Null(activity.GetTagItem(WorkflowTelemetry.Tags.AttemptNumber));
    }

    [Fact]
    public void StartStepActivity_resumes_an_explicit_parent_context_across_a_transport_boundary()
    {
        using var listener = ListenToWorkflowActivitySource();

        using var producerActivity = WorkflowTelemetry.StartStepActivity(
            WorkflowTelemetry.ActivityNames.Dispatch, Guid.NewGuid(), Guid.NewGuid(), kind: ActivityKind.Producer);
        Assert.NotNull(producerActivity);

        // Simulate the trace context crossing a transport boundary (Service Bus application
        // properties, or the in-process delivery record) rather than staying ambient in-process.
        var (traceParent, traceState) = WorkflowTraceContext.Capture(producerActivity);
        producerActivity.Dispose();

        var parentContext = WorkflowTraceContext.TryParse(traceParent, traceState);
        Assert.NotNull(parentContext);

        using var consumerActivity = WorkflowTelemetry.StartStepActivity(
            WorkflowTelemetry.ActivityNames.Consume,
            Guid.NewGuid(),
            Guid.NewGuid(),
            kind: ActivityKind.Consumer,
            parentContext: parentContext);

        Assert.NotNull(consumerActivity);
        Assert.Equal(producerActivity.TraceId, consumerActivity.TraceId);
        Assert.Equal(producerActivity.SpanId, consumerActivity.ParentSpanId);
    }

    // Deliberately no test asserting StartStepActivity returns null with no listener registered:
    // AutoCast.Workflow's ActivitySource is process-wide, and this test assembly runs multiple test
    // collections in parallel, several of which register their own listener on it for the duration
    // of their own test - so "no listener is sampling" cannot be guaranteed process-wide at any
    // point without serializing the entire suite. Every call site null-guards
    // (`activity?.SetTag(...)`) regardless, so the null path is still exercised in practice whenever
    // OpenTelemetry itself has no sampler configured (e.g. a host with tracing disabled).

    internal static ActivityListener ListenToWorkflowActivitySource()
    {
        var listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == WorkflowTelemetry.ActivitySourceName,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllData
        };
        ActivitySource.AddActivityListener(listener);
        return listener;
    }
}
