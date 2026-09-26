using System.Diagnostics;

namespace AutoCast.Application.Workflow.Diagnostics;

/// <summary>
/// Carries a W3C trace context (<c>traceparent</c> / <c>tracestate</c>) across a workflow-step
/// dispatch transport boundary (Azure Service Bus message application properties, or the in-process
/// fallback's delivery record) so the consumer side can resume the same trace the dispatcher started
/// (TASK-OBS-02), rather than each side producing an unrelated, unlinked trace.
/// </summary>
/// <remarks>
/// Only the opaque W3C identifiers are carried - never a header/property containing a secret,
/// provider payload, or generated media. Service Bus's own SDK-level tracing (when enabled) already
/// propagates trace context automatically for its own spans; these helpers are the explicit,
/// testable mechanism this codebase relies on instead of depending on that being configured.
/// </remarks>
public static class WorkflowTraceContext
{
    /// <summary>The W3C Trace Context <c>traceparent</c> property/header name.</summary>
    public const string TraceParentPropertyName = "traceparent";

    /// <summary>The W3C Trace Context <c>tracestate</c> property/header name.</summary>
    public const string TraceStatePropertyName = "tracestate";

    /// <summary>
    /// Captures the given activity's W3C trace context, or <c>(null, null)</c> if there is none
    /// (no listener sampling the activity, or <paramref name="activity"/> is <see langword="null"/>).
    /// </summary>
    public static (string? TraceParent, string? TraceState) Capture(Activity? activity) =>
        activity is null
            ? (null, null)
            : (activity.Id, string.IsNullOrEmpty(activity.TraceStateString) ? null : activity.TraceStateString);

    /// <summary>
    /// Stamps <paramref name="activity"/>'s W3C trace context onto a transport property bag (e.g. a
    /// Service Bus message's <c>ApplicationProperties</c>), overwriting any existing values.
    /// </summary>
    public static void Stamp(IDictionary<string, object> properties, Activity? activity)
    {
        ArgumentNullException.ThrowIfNull(properties);

        var (traceParent, traceState) = Capture(activity);
        if (traceParent is not null)
        {
            properties[TraceParentPropertyName] = traceParent;
        }

        if (traceState is not null)
        {
            properties[TraceStatePropertyName] = traceState;
        }
    }

    /// <summary>
    /// Extracts a parent <see cref="ActivityContext"/> from a transport property bag previously
    /// stamped by <see cref="Stamp"/>, or <see langword="null"/> if absent or unparsable.
    /// </summary>
    public static ActivityContext? TryExtract(IReadOnlyDictionary<string, object> properties)
    {
        ArgumentNullException.ThrowIfNull(properties);

        if (!properties.TryGetValue(TraceParentPropertyName, out var rawTraceParent) ||
            rawTraceParent is not string traceParent)
        {
            return null;
        }

        var traceState = properties.TryGetValue(TraceStatePropertyName, out var rawTraceState)
            ? rawTraceState as string
            : null;

        return TryParse(traceParent, traceState);
    }

    /// <summary>
    /// Parses a raw <c>traceparent</c> (and optional <c>tracestate</c>) pair into an
    /// <see cref="ActivityContext"/>, or <see langword="null"/> if <paramref name="traceParent"/> is
    /// missing or malformed.
    /// </summary>
    public static ActivityContext? TryParse(string? traceParent, string? traceState) =>
        !string.IsNullOrEmpty(traceParent) && ActivityContext.TryParse(traceParent, traceState, out var context)
            ? context
            : null;
}
