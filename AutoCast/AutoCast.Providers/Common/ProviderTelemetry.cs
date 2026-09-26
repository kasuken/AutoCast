using System.Diagnostics.Metrics;

namespace AutoCast.Providers.Common;

/// <summary>
/// The shared <see cref="Meter"/> used to record outbound provider-call latency, instrumented at
/// <see cref="ProviderCallExecutor.ExecuteAsync{TValue}"/> - the single seam every provider adapter
/// (<c>ILLMProvider</c>, <c>IResearchProvider</c>, <c>IVoiceProvider</c>, <c>IImageProvider</c>,
/// <c>IVideoGenerator</c>, ...) calls through - so whichever concrete provider is plugged in later
/// (e.g. Wan 2.2 on RunPod, a YouTube upload adapter, a real LLM vendor) gets latency recorded for
/// free, without any further instrument registration (TASK-OBS-03; see GitHub issue #139).
/// </summary>
/// <remarks>
/// A distinct <see cref="Meter"/> from
/// <c>AutoCast.Application.Workflow.Diagnostics.WorkflowTelemetry</c>'s <c>"AutoCast.Workflow"</c>
/// Meter, rather than sharing it, because <c>AutoCast.Providers</c> sits below
/// <c>AutoCast.Application</c> in the solution's dependency direction (Providers may only reference
/// Domain; Application references Providers) and so cannot see that type. This Meter must still be
/// registered with the OpenTelemetry pipeline configured in
/// <c>AutoCast.Infrastructure.DependencyInjection.ObservabilityServiceCollectionExtensions</c> (via
/// <c>AddMeter(MeterName)</c>) for its measurements to actually be exported. Only the provider name
/// (a fixed adapter identifier, e.g. <c>"RunPod"</c>, never a request payload) and the failure's
/// <see cref="ProviderFailureCategory"/> are ever recorded as tags - never secrets, correlation
/// identifiers, or raw request/response content.
/// </remarks>
public static class ProviderTelemetry
{
    /// <summary>The name under which provider-call measurements are registered with OpenTelemetry metrics.</summary>
    public const string MeterName = "AutoCast.Providers";

    /// <summary>The shared <see cref="Meter"/> for provider-call latency measurements.</summary>
    public static readonly Meter Meter = new(MeterName);

    /// <summary>The duration, in milliseconds, of a single outbound provider call.</summary>
    public static readonly Histogram<double> CallDuration = Meter.CreateHistogram<double>(
        "autocast.provider.call.duration",
        unit: "ms",
        description: "Duration of an outbound provider call, tagged by provider name and outcome.");

    /// <summary>Well-known, secret-free tag names applied to provider-call measurements.</summary>
    public static class Tags
    {
        /// <summary>The provider adapter's fixed name (e.g. <c>"RunPod"</c>), never a request payload.</summary>
        public const string ProviderName = "autocast.provider.name";

        /// <summary>The outcome of the call; one of <see cref="Outcomes"/>.</summary>
        public const string Outcome = "autocast.provider.call.outcome";

        /// <summary>The <see cref="ProviderFailureCategory"/> of a failed call, as its enum name.</summary>
        public const string FailureCategory = "autocast.provider.failure_category";
    }

    /// <summary>
    /// The bounded set of outcomes recorded on <see cref="CallDuration"/> - deliberately a small fixed
    /// enum of tag values, never a raw identifier or free-form string, so the metric's cardinality
    /// stays bounded.
    /// </summary>
    public static class Outcomes
    {
        /// <summary>The provider call completed successfully.</summary>
        public const string Succeeded = "succeeded";

        /// <summary>The provider call failed (timed out, or returned an invalid response).</summary>
        public const string Failed = "failed";
    }

    /// <summary>
    /// Records a completed provider call's duration on <see cref="CallDuration"/>, tagged only by the
    /// bounded provider name, outcome, and (for a failure) failure category - never a raw identifier
    /// or payload.
    /// </summary>
    /// <param name="providerName">The provider adapter's fixed name.</param>
    /// <param name="outcome">The call's outcome; one of <see cref="Outcomes"/>.</param>
    /// <param name="failureCategory">The failure category, when <paramref name="outcome"/> is <see cref="Outcomes.Failed"/>.</param>
    /// <param name="elapsedMilliseconds">The elapsed duration of the call, in milliseconds.</param>
    public static void RecordCall(
        string providerName, string outcome, ProviderFailureCategory? failureCategory, double elapsedMilliseconds)
    {
        if (failureCategory is { } category)
        {
            CallDuration.Record(
                elapsedMilliseconds,
                new KeyValuePair<string, object?>(Tags.ProviderName, providerName),
                new KeyValuePair<string, object?>(Tags.Outcome, outcome),
                new KeyValuePair<string, object?>(Tags.FailureCategory, category.ToString()));
            return;
        }

        CallDuration.Record(
            elapsedMilliseconds,
            new KeyValuePair<string, object?>(Tags.ProviderName, providerName),
            new KeyValuePair<string, object?>(Tags.Outcome, outcome));
    }
}
