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

    /// <summary>
    /// The duration, in milliseconds, of a full workflow-step attempt: from the moment execution
    /// actually starts (after the idempotency guard passes) through its persisted terminal outcome
    /// (TASK-OBS-03; see GitHub issue #139). Distinct from <see cref="StageEffectDuration"/>, which
    /// only covers the inner provider call.
    /// </summary>
    public static readonly Histogram<double> StepDuration = Meter.CreateHistogram<double>(
        "autocast.workflow.step.duration",
        unit: "ms",
        description: "Duration of a full workflow-step attempt, from execution start to its persisted terminal outcome.");

    /// <summary>
    /// The delay, in milliseconds, between a workflow-step attempt being dispatched
    /// (<see cref="WorkflowStepDispatchMessage.DispatchedAtUtc"/>) and its execution actually
    /// starting - i.e. how long the attempt waited in the dispatch transport (TASK-OBS-03).
    /// </summary>
    public static readonly Histogram<double> QueueDelay = Meter.CreateHistogram<double>(
        "autocast.workflow.step.queue_delay",
        unit: "ms",
        description: "Delay between a workflow-step attempt being dispatched and its execution starting.");

    /// <summary>
    /// Counts workflow-step attempts, tagged by stage (<see cref="Tags.WorkflowStepKey"/>) and
    /// terminal outcome (<see cref="Outcomes"/>) - the basis for a per-stage failure rate
    /// (TASK-OBS-03).
    /// </summary>
    public static readonly Counter<long> StepAttempts = Meter.CreateCounter<long>(
        "autocast.workflow.step.attempts",
        description: "Count of workflow-step attempts, tagged by stage and terminal outcome.");

    /// <summary>
    /// Counts workflow-step retry attempts - both Hangfire-scheduled (<see cref="WorkflowRetryProcessor"/>)
    /// and user-initiated (<see cref="WorkflowStepRetryCommand"/>) - tagged by stage and outcome
    /// (<see cref="RetryOutcomes"/>) (TASK-OBS-03).
    /// </summary>
    public static readonly Counter<long> RetryAttempts = Meter.CreateCounter<long>(
        "autocast.workflow.step.retry_attempts",
        description: "Count of workflow-step retry attempts, tagged by stage and outcome.");

    /// <summary>
    /// Counts detected "stuck, failing, or delayed" conditions (TASK-OBS-05; GitHub issue #138),
    /// tagged by <see cref="Tags.SignalKind"/> and, where applicable, the bounded stage key - the
    /// queryable, alertable signal a future Azure Monitor alert rule attaches to, reusing this
    /// existing Meter rather than a parallel one per <c>ProductionHealthMonitor</c>'s own
    /// remarks.
    /// </summary>
    public static readonly Counter<long> ProductionHealthSignals = Meter.CreateCounter<long>(
        "autocast.workflow.health_signal",
        description: "Count of detected stuck/failing/delayed Production conditions, tagged by signal kind and stage.");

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

        /// <summary>The owning <c>Channel</c> identifier (TASK-OBS-05).</summary>
        public const string ChannelId = "autocast.channel.id";

        /// <summary>The kind of detected health condition; one of <see cref="ProductionHealthSignalKind"/>'s names.</summary>
        public const string SignalKind = "autocast.workflow.health_signal.kind";
    }

    /// <summary>
    /// The bounded set of terminal outcomes recorded on <see cref="StepDuration"/> and
    /// <see cref="StepAttempts"/> (TASK-OBS-03). Deliberately a small fixed enum of tag values - never
    /// a raw identifier or free-form string - so the metric's cardinality stays bounded.
    /// </summary>
    public static class Outcomes
    {
        /// <summary>The step attempt completed successfully.</summary>
        public const string Succeeded = "succeeded";

        /// <summary>The step attempt failed (whether or not it will be retried).</summary>
        public const string Failed = "failed";

        /// <summary>The step attempt was interrupted by a workflow cancellation request.</summary>
        public const string Cancelled = "cancelled";

        /// <summary>
        /// The step attempt's stage effect paused it for a pending approval (TASK-APPROVAL-01)
        /// rather than completing it.
        /// </summary>
        public const string WaitingForApproval = "waiting-for-approval";
    }

    /// <summary>
    /// The bounded set of outcomes recorded on <see cref="RetryAttempts"/> (TASK-OBS-03), matching the
    /// outcomes already tagged on the <see cref="ActivityNames.Retry"/> activity in
    /// <see cref="WorkflowRetryProcessor"/>.
    /// </summary>
    public static class RetryOutcomes
    {
        /// <summary>The retried attempt was persisted and successfully redispatched for execution.</summary>
        public const string Redispatched = "redispatched";

        /// <summary>The step was not the production's current failed, retryable step.</summary>
        public const string NotRetryable = "not-retryable";

        /// <summary>The owning workflow execution was already cancelled.</summary>
        public const string ExecutionCancelled = "execution-cancelled";

        /// <summary>The owning production no longer exists.</summary>
        public const string ProductionNotFound = "production-not-found";

        /// <summary>A concurrent writer already progressed the production before this retry could persist.</summary>
        public const string LostConcurrencyRace = "lost-concurrency-race";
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
    /// Records a workflow-step attempt's terminal outcome on both <see cref="StepDuration"/> and
    /// <see cref="StepAttempts"/> (TASK-OBS-03), tagged only by the bounded stage key and
    /// <paramref name="outcome"/> (one of <see cref="Outcomes"/>) - never a raw identifier.
    /// </summary>
    /// <param name="stepKey">The stable stage key (e.g. <c>"generate-script"</c>).</param>
    /// <param name="outcome">The terminal outcome; one of <see cref="Outcomes"/>.</param>
    /// <param name="elapsedMilliseconds">The elapsed duration of the step attempt, in milliseconds.</param>
    public static void RecordStepOutcome(string stepKey, string outcome, double elapsedMilliseconds)
    {
        var tags = new KeyValuePair<string, object?>[]
        {
            new(Tags.WorkflowStepKey, stepKey),
            new(Tags.Outcome, outcome)
        };

        StepDuration.Record(elapsedMilliseconds, tags);
        StepAttempts.Add(1, tags);
    }

    /// <summary>
    /// Records the delay between a step attempt being dispatched and its execution starting on
    /// <see cref="QueueDelay"/> (TASK-OBS-03), tagged only by the bounded stage key.
    /// </summary>
    /// <param name="stepKey">The stable stage key (e.g. <c>"generate-script"</c>).</param>
    /// <param name="elapsedMilliseconds">The queue delay, in milliseconds; negative values are clamped to zero.</param>
    public static void RecordQueueDelay(string stepKey, double elapsedMilliseconds) =>
        QueueDelay.Record(
            Math.Max(0, elapsedMilliseconds),
            new KeyValuePair<string, object?>(Tags.WorkflowStepKey, stepKey));

    /// <summary>
    /// Records a retry attempt's outcome on <see cref="RetryAttempts"/> (TASK-OBS-03), tagged only by
    /// the bounded stage key and <paramref name="outcome"/> (one of <see cref="RetryOutcomes"/>).
    /// </summary>
    /// <param name="stepKey">The stable stage key (e.g. <c>"generate-script"</c>) of the step being retried.</param>
    /// <param name="outcome">The retry outcome; one of <see cref="RetryOutcomes"/>.</param>
    public static void RecordRetryAttempt(string stepKey, string outcome) =>
        RetryAttempts.Add(
            1,
            new KeyValuePair<string, object?>(Tags.WorkflowStepKey, stepKey),
            new KeyValuePair<string, object?>(Tags.Outcome, outcome));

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
