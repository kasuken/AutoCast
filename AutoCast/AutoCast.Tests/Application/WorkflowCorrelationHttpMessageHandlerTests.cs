using System.Diagnostics;
using System.Net;
using AutoCast.Application.Workflow.Diagnostics;
using AutoCast.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;

namespace AutoCast.Tests.Application;

/// <summary>
/// Unit tests for <see cref="WorkflowCorrelationHttpMessageHandler"/> (TASK-OBS-02): the
/// forward-looking groundwork that will let a future RunPod/YouTube/Blob Storage HTTP client inherit
/// trace-context and correlation-identifier propagation "for free". Uses a fake inner
/// <see cref="HttpMessageHandler"/> so the propagation logic is proven without any real network call
/// or a concrete provider client existing yet.
/// </summary>
public sealed class WorkflowCorrelationHttpMessageHandlerTests
{
    [Fact]
    public async Task SendAsync_stamps_the_current_activity_s_trace_context_and_correlation_headers()
    {
        using var listener = WorkflowTelemetryTests.ListenToWorkflowActivitySource();

        var productionId = Guid.NewGuid();
        var executionId = Guid.NewGuid();
        var stepId = Guid.NewGuid();
        using var activity = WorkflowTelemetry.StartStepActivity(
            WorkflowTelemetry.ActivityNames.Execute, productionId, executionId, stepId, "generate-video", attemptNumber: 3);
        Assert.NotNull(activity);

        HttpRequestMessage? capturedRequest = null;
        var fakeInnerHandler = new FakeProviderHttpMessageHandler((request, _) =>
        {
            capturedRequest = request;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
        });

        using var handler = new WorkflowCorrelationHttpMessageHandler(
            NullLogger<WorkflowCorrelationHttpMessageHandler>.Instance)
        {
            InnerHandler = fakeInnerHandler
        };
        using var client = new HttpClient(handler);

        await client.GetAsync("https://runpod.example.test/v2/run");

        Assert.NotNull(capturedRequest);
        Assert.True(capturedRequest.Headers.Contains(WorkflowTraceContext.TraceParentPropertyName));
        Assert.Equal(activity.Id, capturedRequest.Headers.GetValues(WorkflowTraceContext.TraceParentPropertyName).Single());
        Assert.Equal(
            productionId.ToString(),
            capturedRequest.Headers.GetValues(WorkflowCorrelationHttpMessageHandler.ProductionIdHeaderName).Single());
        Assert.Equal(
            executionId.ToString(),
            capturedRequest.Headers.GetValues(WorkflowCorrelationHttpMessageHandler.WorkflowExecutionIdHeaderName).Single());
        Assert.Equal(
            stepId.ToString(),
            capturedRequest.Headers.GetValues(WorkflowCorrelationHttpMessageHandler.WorkflowStepIdHeaderName).Single());
        Assert.Equal(
            "3", capturedRequest.Headers.GetValues(WorkflowCorrelationHttpMessageHandler.AttemptNumberHeaderName).Single());
    }

    [Fact]
    public async Task SendAsync_adds_no_correlation_headers_when_no_activity_is_current()
    {
        Activity.Current = null;

        HttpRequestMessage? capturedRequest = null;
        var fakeInnerHandler = new FakeProviderHttpMessageHandler((request, _) =>
        {
            capturedRequest = request;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
        });

        using var handler = new WorkflowCorrelationHttpMessageHandler(
            NullLogger<WorkflowCorrelationHttpMessageHandler>.Instance)
        {
            InnerHandler = fakeInnerHandler
        };
        using var client = new HttpClient(handler);

        await client.GetAsync("https://runpod.example.test/v2/run");

        Assert.NotNull(capturedRequest);
        Assert.False(capturedRequest.Headers.Contains(WorkflowTraceContext.TraceParentPropertyName));
        Assert.False(capturedRequest.Headers.Contains(WorkflowCorrelationHttpMessageHandler.ProductionIdHeaderName));
    }

    [Fact]
    public async Task SendAsync_returns_the_inner_handler_s_response_unchanged()
    {
        var fakeInnerHandler = new FakeProviderHttpMessageHandler(
            (_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.Accepted)));

        using var handler = new WorkflowCorrelationHttpMessageHandler(
            NullLogger<WorkflowCorrelationHttpMessageHandler>.Instance)
        {
            InnerHandler = fakeInnerHandler
        };
        using var client = new HttpClient(handler);

        var response = await client.GetAsync("https://runpod.example.test/v2/status/abc");

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        Assert.Equal(1, fakeInnerHandler.RequestCount);
    }

    [Fact]
    public void StampCorrelationHeaders_never_overwrites_a_header_the_caller_already_set()
    {
        using var listener = WorkflowTelemetryTests.ListenToWorkflowActivitySource();
        using var activity = WorkflowTelemetry.StartStepActivity(
            WorkflowTelemetry.ActivityNames.Execute, Guid.NewGuid(), Guid.NewGuid());
        Assert.NotNull(activity);

        using var request = new HttpRequestMessage(HttpMethod.Get, "https://runpod.example.test/v2/run");
        request.Headers.TryAddWithoutValidation(WorkflowTraceContext.TraceParentPropertyName, "caller-supplied-value");

        WorkflowCorrelationHttpMessageHandler.StampCorrelationHeaders(request, activity);

        Assert.Equal(
            "caller-supplied-value", request.Headers.GetValues(WorkflowTraceContext.TraceParentPropertyName).Single());
    }
}
