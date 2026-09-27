using System.Net;
using System.Text;
using System.Text.Json;
using AutoCast.Providers.Common;
using AutoCast.Providers.Video;
using AutoCast.Tests.Support.Fakes;

namespace AutoCast.Tests.Providers;

/// <summary>
/// Contract tests for <see cref="RunPodVideoGenerator"/> using a fake <see cref="HttpMessageHandler"/>
/// with canned responses per DISC-07's exact request/response shape - no live credentials or network access.
/// </summary>
public sealed class RunPodVideoGeneratorTests
{
    private static readonly ProviderCallOptions Options = ProviderCallOptions.Create(TimeSpan.FromSeconds(5));

    [Fact]
    public async Task SubmitAsync_WhenNotConfigured_FailsClosedWithoutCallingHttp()
    {
        var handler = new FakeHttpMessageHandler(_ => throw new InvalidOperationException("Should not be called."));
        var generator = CreateGenerator(handler, new RunPodProviderSettings(null, null));

        var outcome = await generator.SubmitAsync(SubmitRequest(), Options, CancellationToken.None);

        Assert.False(outcome.IsSuccess);
        Assert.Equal(ProviderFailureCategory.Configuration, outcome.Failure!.Category);
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task SubmitAsync_WhenAccepted_ReturnsRemoteJobId()
    {
        var handler = new FakeHttpMessageHandler(request =>
        {
            Assert.Equal("/v2/fake-endpoint/run", request.RequestUri!.AbsolutePath);
            Assert.Equal("Bearer fake-key", request.Headers.Authorization!.ToString());
            return JsonResponse(HttpStatusCode.OK, new { id = "job-123", status = "IN_QUEUE" });
        });
        var generator = CreateGenerator(handler, ValidSettings());

        var outcome = await generator.SubmitAsync(SubmitRequest(), Options, CancellationToken.None);

        Assert.True(outcome.IsSuccess);
        Assert.Equal("job-123", outcome.Value!.RemoteJobId);
    }

    [Fact]
    public async Task GetStatusAsync_WhenPending_ReturnsQueuedWithNoClipContent()
    {
        var handler = new FakeHttpMessageHandler(_ =>
            JsonResponse(HttpStatusCode.OK, new { id = "job-123", status = "IN_QUEUE" }));
        var generator = CreateGenerator(handler, ValidSettings());

        var outcome = await generator.GetStatusAsync("job-123", Options, CancellationToken.None);

        Assert.True(outcome.IsSuccess);
        Assert.Equal(VideoGenerationStatus.Queued, outcome.Value!.Status);
        Assert.Null(outcome.Value.ClipContent);
    }

    [Fact]
    public async Task GetStatusAsync_WhenRunning_ReturnsRunning()
    {
        var handler = new FakeHttpMessageHandler(_ =>
            JsonResponse(HttpStatusCode.OK, new { id = "job-123", status = "IN_PROGRESS" }));
        var generator = CreateGenerator(handler, ValidSettings());

        var outcome = await generator.GetStatusAsync("job-123", Options, CancellationToken.None);

        Assert.True(outcome.IsSuccess);
        Assert.Equal(VideoGenerationStatus.Running, outcome.Value!.Status);
    }

    [Fact]
    public async Task GetStatusAsync_WhenCompleted_DownloadsClipContentFromVideoUrl()
    {
        var clipBytes = new byte[] { 1, 2, 3, 4 };
        var handler = new FakeHttpMessageHandler(request =>
        {
            if (request.RequestUri!.AbsolutePath.Contains("status", StringComparison.Ordinal))
            {
                return JsonResponse(HttpStatusCode.OK, new
                {
                    id = "job-123",
                    status = "COMPLETED",
                    output = new { videoUrl = "https://cdn.runpod.test/clip.mp4" }
                });
            }

            Assert.Equal("https://cdn.runpod.test/clip.mp4", request.RequestUri!.ToString());
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new ByteArrayContent(clipBytes) { Headers = { ContentType = new("video/mp4") } }
            };
        });
        var generator = CreateGenerator(handler, ValidSettings());

        var outcome = await generator.GetStatusAsync("job-123", Options, CancellationToken.None);

        Assert.True(outcome.IsSuccess);
        var result = outcome.Value!;
        Assert.Equal(VideoGenerationStatus.Completed, result.Status);
        Assert.Equal(clipBytes, result.ClipContent);
        Assert.Equal("video/mp4", result.ContentType);
    }

    [Fact]
    public async Task GetStatusAsync_WhenFailed_ReturnsFailureReason()
    {
        var handler = new FakeHttpMessageHandler(_ =>
            JsonResponse(HttpStatusCode.OK, new { id = "job-123", status = "FAILED", error = "Out of memory" }));
        var generator = CreateGenerator(handler, ValidSettings());

        var outcome = await generator.GetStatusAsync("job-123", Options, CancellationToken.None);

        Assert.True(outcome.IsSuccess);
        Assert.Equal(VideoGenerationStatus.Failed, outcome.Value!.Status);
        Assert.Equal("Out of memory", outcome.Value.FailureReason);
    }

    [Fact]
    public async Task GetStatusAsync_WhenMalformedJson_FailsWithValidationCategory()
    {
        var handler = new FakeHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("not json at all", Encoding.UTF8, "application/json")
        });
        var generator = CreateGenerator(handler, ValidSettings());

        var outcome = await generator.GetStatusAsync("job-123", Options, CancellationToken.None);

        Assert.False(outcome.IsSuccess);
        Assert.Equal(ProviderFailureCategory.Validation, outcome.Failure!.Category);
    }

    [Fact]
    public async Task GetStatusAsync_WhenRateLimited_FailsWithRateLimitedCategory()
    {
        var handler = new FakeHttpMessageHandler(_ =>
        {
            var response = new HttpResponseMessage(HttpStatusCode.TooManyRequests);
            response.Headers.Add("Retry-After", "10");
            return response;
        });
        var generator = CreateGenerator(handler, ValidSettings());

        var outcome = await generator.GetStatusAsync("job-123", Options, CancellationToken.None);

        Assert.False(outcome.IsSuccess);
        Assert.Equal(ProviderFailureCategory.RateLimited, outcome.Failure!.Category);
        Assert.True(outcome.Failure.IsRetryable);
    }

    [Fact]
    public async Task GetStatusAsync_WhenCallExceedsTimeout_FailsWithTransientCategory()
    {
        var handler = new SlowHttpMessageHandler(TimeSpan.FromSeconds(5));
        var generator = CreateGenerator(handler, ValidSettings());
        var shortTimeoutOptions = ProviderCallOptions.Create(TimeSpan.FromMilliseconds(20));

        var outcome = await generator.GetStatusAsync("job-123", shortTimeoutOptions, CancellationToken.None);

        Assert.False(outcome.IsSuccess);
        Assert.Equal(ProviderFailureCategory.Transient, outcome.Failure!.Category);
    }

    [Fact]
    public async Task GetStatusAsync_WhenUnauthorized_FailsWithPermanentCategoryAndRedactsKey()
    {
        var handler = new FakeHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.Unauthorized));
        var generator = CreateGenerator(handler, ValidSettings());

        var outcome = await generator.GetStatusAsync("job-123", Options, CancellationToken.None);

        Assert.False(outcome.IsSuccess);
        Assert.Equal(ProviderFailureCategory.Permanent, outcome.Failure!.Category);
        Assert.DoesNotContain("fake-key", outcome.Failure.Message, StringComparison.Ordinal);
    }

    private static RunPodVideoGenerator CreateGenerator(HttpMessageHandler handler, RunPodProviderSettings settings)
    {
        var httpClient = new HttpClient(handler) { BaseAddress = new Uri("https://api.runpod.ai/v2/fake-endpoint/") };
        return new RunPodVideoGenerator(httpClient, settings);
    }

    private static RunPodProviderSettings ValidSettings() => new("fake-endpoint", "fake-key");

    private static VideoGenerationRequest SubmitRequest() => new()
    {
        SceneId = Guid.NewGuid(),
        Prompt = "A rainbow forming over a droplet.",
        DurationSeconds = 6
    };

    private static HttpResponseMessage JsonResponse(HttpStatusCode statusCode, object body) =>
        new(statusCode) { Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json") };

    private sealed class SlowHttpMessageHandler(TimeSpan delay) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            await Task.Delay(delay, cancellationToken);
            return JsonResponse(HttpStatusCode.OK, new { id = "job-123", status = "IN_QUEUE" });
        }
    }
}
