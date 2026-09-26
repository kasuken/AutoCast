using System.Diagnostics;
using System.Diagnostics.Metrics;
using AutoCast.Application.Workflow;

namespace AutoCast.Application.Workflow.Diagnostics;

/// <summary>
/// The shared <see cref="ActivitySource"/> and <see cref="Meter"/> used to correlate a single
/// workflow-step attempt (dispatch, Hangfire-driven retry, Service Bus / in-process transport
/// hand-off, and stage-effect execution) across process and transport boundaries (TASK-OBS-02; see
/// docs/DEVELOPMENT.md "Observability" and GitHub issue #134).
/// </summary>
/// <remarks>
/// Both the <see cref="ActivitySource"/> and <see cref="Meter"/> must be registered with the
/// OpenTelemetry pipeline configured in
/// <c>AutoCast.Infrastructure.DependencyInjection.ObservabilityServiceCollectionExtensions</c> (via
/// <c>AddSource(ActivitySourceName)</c> / <c>AddMeter(MeterName)</c>) for their emitted activities
/// and measurements to actually be exported; declaring them here without that registration would
/// silently produce no telemetry. Only IDs, stage keys, attempt numbers, and durations are ever
/// recorded as tags - never provider payloads, secrets, or full request/response bodies.
/// </remarks>
public static class WorkflowTelemetry
{
    /// <summary>The name under which workflow-step activities are registered with OpenTelemetry tracing.</summary>
    public const string ActivitySourceName = "AutoCast.Workflow";

    /// <summary>The name under which workflow-step measurements are registered with OpenTelemetry metrics.</summary>
    public const string MeterName = "AutoCast.Workflow";

    /// <summary>The shared <see cref="ActivitySource"/> for workflow-step correlation activities.</summary>
    public static readonly ActivitySource ActivitySource = new(ActivitySourceName);

    /// <summary>The shared <see cref="Meter"/> for workflow-step latency measurements.</summary>
    public static readonly Meter Meter = new(MeterName);

    /// <summary>The duration, in milliseconds, of a stage effect's provider call for a single step attempt.</summary>
    public static readonly Histogram<double> StageEffectDuration = Meter.CreateHistogram<double>(
        "autocast.workflow.stage_effect.duration",
        unit: "ms",
        description: "Duration of a workflow step's stage-effect (provider) call.");

    /// <summary>The duration, in milliseconds, of an outbound HTTP call made to an external provider.</summary>
    public static readonly Histogram<double> ProviderHttpCallDuration = Meter.CreateHistogram<double>(
        "autocast.workflow.provider_http_call.duration",
        unit: "ms",
        description: "Duration of an outbound HTTP call to an external provider (e.g. RunPod, YouTube, Blob Storage).");

    /// <summary>Well-known, secret-free tag names applied to workflow-step activities and log scopes.</summary>
    public static class Tags
    {
        /// <summary>The owning <c>Production</c> identifier.</summary>
        public const string ProductionId = "autocast.production.id";

        /// <summary>The <c>WorkflowExecution</c> identifier.</summary>
        public const string WorkflowExecutionId = "autocast.workflow_execution.id";

        /// <summary>The <c>WorkflowStep</c> identifier.</summary>
        public const string WorkflowStepId = "autocast.workflow_step.id";

        /// <summary>The stable stage key (e.g. <c>"generate-script"</c>).</summary>
        public const string WorkflowStepKey = "autocast.workflow_step.key";

        /// <summary>The 1-based attempt number of the step being processed.</summary>
        public const string AttemptNumber = "autocast.workflow_step.attempt";

        /// <summary>The outcome of the operation the activity represents (e.g. <c>"succeeded"</c>, <c>"failed"</c>).</summary>
        public const string Outcome = "autocast.workflow_step.outcome";
    }

    /// <summary>Well-known activity (span) names for the workflow-step correlation lifecycle.</summary>
    public static class ActivityNames
    {
        /// <summary>The dispatcher handing a step attempt off to the Service Bus or in-process transport.</summary>
        public const string Dispatch = "autocast.workflow.step.dispatch";

        /// <summary>The transport processor receiving a step attempt before invoking the executor.</summary>
        public const string Consume = "autocast.workflow.step.consume";

        /// <summary>The idempotency-guarded execution of a single step attempt (<see cref="IWorkflowStepExecutor"/>).</summary>
        public const string Execute = "autocast.workflow.step.execute";

        /// <summary>The Hangfire-invoked processing of a scheduled retry (<see cref="IWorkflowRetryProcessor"/>).</summary>
        public const string Retry = "autocast.workflow.step.retry";
    }

    /// <summary>
    /// Starts (and tags) an <see cref="Activity"/> representing one stage of a workflow-step
    /// attempt's lifecycle, or returns <see langword="null"/> when no listener is sampling
    /// <see cref="ActivitySource"/>.
    /// </summary>
    /// <param name="name">The activity name; use one of <see cref="ActivityNames"/>.</param>
    /// <param name="productionId">The owning production.</param>
    /// <param name="workflowExecutionId">The workflow execution.</param>
    /// <param name="workflowStepId">The workflow step, when already known.</param>
    /// <param name="stepKey">The stage key, when already known.</param>
    /// <param name="attemptNumber">The 1-based attempt number, when already known.</param>
    /// <param name="kind">The activity's span kind (defaults to <see cref="ActivityKind.Internal"/>).</param>
    /// <param name="parentContext">
    /// An explicit parent trace context extracted from an inbound transport message, when this
    /// activity resumes a trace that crossed a process boundary (Service Bus / in-process dispatch).
    /// When omitted, the ambient <see cref="Activity.Current"/> (if any) is used as the parent.
    /// </param>
    /// <returns>The started, tagged activity, or <see langword="null"/> if tracing is not sampled.</returns>
    public static Activity? StartStepActivity(
        string name,
        Guid productionId,
        Guid workflowExecutionId,
        Guid? workflowStepId = null,
        string? stepKey = null,
        int? attemptNumber = null,
        ActivityKind kind = ActivityKind.Internal,
        ActivityContext? parentContext = null)
    {
        var activity = parentContext.HasValue
            ? ActivitySource.StartActivity(name, kind, parentContext.Value)
            : ActivitySource.StartActivity(name, kind);

        if (activity is null)
        {
            return null;
        }

        activity.SetTag(Tags.ProductionId, productionId);
        activity.SetTag(Tags.WorkflowExecutionId, workflowExecutionId);

        if (workflowStepId is { } stepId)
        {
            activity.SetTag(Tags.WorkflowStepId, stepId);
        }

        if (stepKey is not null)
        {
            activity.SetTag(Tags.WorkflowStepKey, stepKey);
        }

        if (attemptNumber is { } attempt)
        {
            activity.SetTag(Tags.AttemptNumber, attempt);
        }

        return activity;
    }
}
