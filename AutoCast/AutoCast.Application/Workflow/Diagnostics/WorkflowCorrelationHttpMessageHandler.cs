using System.Diagnostics;
using AutoCast.Application.Workflow;
using Microsoft.Extensions.Logging;

namespace AutoCast.Application.Workflow.Diagnostics;

/// <summary>
/// Forward-looking groundwork (TASK-OBS-02) for the outbound HTTP clients later content/media
/// epics will add for RunPod (Wan 2.2 video generation), YouTube, and Blob Storage: a reusable
/// <see cref="DelegatingHandler"/> that stamps every outbound request with the current workflow
/// step attempt's W3C trace context and safe correlation identifiers, and logs the call's latency
/// and outcome - all without a real provider client existing yet.
/// </summary>
/// <remarks>
/// <para>
/// Reads correlation identifiers from <see cref="Activity.Current"/> - the same activity
/// <see cref="WorkflowTelemetry.StartStepActivity"/> tags around stage-effect execution - rather
/// than a separate ambient store, so a future <c>IVideoGenerator</c>/<c>IThumbnailProvider</c>
/// adapter gets correct correlation "for free" simply by making its HTTP call while that activity
/// is current (which it always is: the stage effect runs entirely within
/// <see cref="WorkflowStepExecutor"/>'s activity scope).
/// </para>
/// <para>
/// Convention for a future named/typed provider <c>HttpClient</c>:
/// <c>services.AddHttpClient(&quot;RunPod&quot;).AddHttpMessageHandler&lt;WorkflowCorrelationHttpMessageHandler&gt;()</c>.
/// </para>
/// <para>
/// Only IDs, the request host, the response status code, and durations are logged or recorded as
/// metrics - never the request/response body, query string, or any header value beyond the
/// trace-context and correlation headers this handler itself adds.
/// </para>
/// </remarks>
public sealed class WorkflowCorrelationHttpMessageHandler : DelegatingHandler
{
    /// <summary>The header carrying the owning production's identifier.</summary>
    public const string ProductionIdHeaderName = "X-AutoCast-Production-Id";

    /// <summary>The header carrying the workflow execution's identifier.</summary>
    public const string WorkflowExecutionIdHeaderName = "X-AutoCast-Workflow-Execution-Id";

    /// <summary>The header carrying the workflow step's identifier.</summary>
    public const string WorkflowStepIdHeaderName = "X-AutoCast-Workflow-Step-Id";

    /// <summary>The header carrying the step attempt's 1-based attempt number.</summary>
    public const string AttemptNumberHeaderName = "X-AutoCast-Attempt-Number";

    private readonly ILogger<WorkflowCorrelationHttpMessageHandler> _logger;

    /// <summary>Creates a <see cref="WorkflowCorrelationHttpMessageHandler"/>.</summary>
    /// <param name="logger">The logger used for outbound-call latency and outcome diagnostics.</param>
    public WorkflowCorrelationHttpMessageHandler(ILogger<WorkflowCorrelationHttpMessageHandler> logger)
    {
        ArgumentNullException.ThrowIfNull(logger);
        _logger = logger;
    }

    /// <inheritdoc />
    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        StampCorrelationHeaders(request, Activity.Current);

        var providerHost = request.RequestUri?.Host ?? "unknown";
        var stopwatch = Stopwatch.StartNew();
        try
        {
            var response = await base.SendAsync(request, cancellationToken).ConfigureAwait(false);
            stopwatch.Stop();

            RecordDuration(providerHost, stopwatch.Elapsed.TotalMilliseconds, success: true);
            _logger.LogInformation(
                "Outbound provider call to {ProviderHost} completed with status {StatusCode} in {ElapsedMs} ms.",
                providerHost,
                (int)response.StatusCode,
                stopwatch.Elapsed.TotalMilliseconds);

            return response;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            stopwatch.Stop();
            RecordDuration(providerHost, stopwatch.Elapsed.TotalMilliseconds, success: false);
            _logger.LogWarning(
                ex,
                "Outbound provider call to {ProviderHost} failed after {ElapsedMs} ms.",
                providerHost,
                stopwatch.Elapsed.TotalMilliseconds);
            throw;
        }
    }

    /// <summary>
    /// Stamps the current activity's W3C trace context and safe correlation identifiers onto
    /// <paramref name="request"/>. Exposed as a static, testable method (rather than only reachable
    /// through <see cref="SendAsync"/>) so a fake <see cref="HttpMessageHandler"/> in tests only
    /// needs to inspect the outgoing request, without exercising a real network call.
    /// </summary>
    public static void StampCorrelationHeaders(HttpRequestMessage request, Activity? activity)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (activity is null)
        {
            return;
        }

        var (traceParent, traceState) = WorkflowTraceContext.Capture(activity);
        TrySetHeader(request, WorkflowTraceContext.TraceParentPropertyName, traceParent);
        TrySetHeader(request, WorkflowTraceContext.TraceStatePropertyName, traceState);

        TrySetHeader(request, ProductionIdHeaderName, activity.GetTagItem(WorkflowTelemetry.Tags.ProductionId)?.ToString());
        TrySetHeader(
            request, WorkflowExecutionIdHeaderName, activity.GetTagItem(WorkflowTelemetry.Tags.WorkflowExecutionId)?.ToString());
        TrySetHeader(request, WorkflowStepIdHeaderName, activity.GetTagItem(WorkflowTelemetry.Tags.WorkflowStepId)?.ToString());
        TrySetHeader(request, AttemptNumberHeaderName, activity.GetTagItem(WorkflowTelemetry.Tags.AttemptNumber)?.ToString());
    }

    private static void TrySetHeader(HttpRequestMessage request, string name, string? value)
    {
        if (string.IsNullOrEmpty(value) || request.Headers.Contains(name))
        {
            return;
        }

        request.Headers.TryAddWithoutValidation(name, value);
    }

    private static void RecordDuration(string providerHost, double elapsedMs, bool success) =>
        WorkflowTelemetry.ProviderHttpCallDuration.Record(
            elapsedMs,
            new KeyValuePair<string, object?>("autocast.provider.host", providerHost),
            new KeyValuePair<string, object?>("autocast.provider_call.success", success));
}
