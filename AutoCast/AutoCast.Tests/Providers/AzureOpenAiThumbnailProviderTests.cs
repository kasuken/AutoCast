using System.Net;
using System.Text;
using System.Text.Json;
using AutoCast.Providers.Common;
using AutoCast.Providers.Image;
using AutoCast.Providers.Llm;
using AutoCast.Tests.Support;

namespace AutoCast.Tests.Providers;

/// <summary>
/// Contract tests for <see cref="AzureOpenAiThumbnailProvider"/> using a fake
/// <see cref="HttpMessageHandler"/> with canned JSON responses (DISC-01) - no live credentials or
/// network access.
/// </summary>
public sealed class AzureOpenAiThumbnailProviderTests
{
    private static readonly ProviderCallOptions Options = ProviderCallOptions.Create(TimeSpan.FromSeconds(5));

    [Fact]
    public async Task GenerateThumbnailAsync_WhenNotConfigured_FailsClosedWithoutCallingHttp()
    {
        var handler = new FakeProviderHttpMessageHandler(
            (_, _) => throw new InvalidOperationException("Should not be called."));
        var provider = CreateProvider(handler, new AzureOpenAiProviderSettings(null, null, null));

        var outcome = await provider.GenerateThumbnailAsync(Request(1), Options, CancellationToken.None);

        Assert.False(outcome.IsSuccess);
        Assert.Equal(ProviderFailureCategory.Configuration, outcome.Failure!.Category);
        Assert.Equal(0, handler.RequestCount);
    }

    [Fact]
    public async Task GenerateThumbnailAsync_WithMultipleCandidates_ReturnsOneCandidatePerCall()
    {
        var handler = new FakeProviderHttpMessageHandler((request, _) =>
        {
            Assert.Contains("images/generations", request.RequestUri!.AbsolutePath, StringComparison.Ordinal);
            return Task.FromResult(JsonResponse(ImageEnvelope(Convert.ToBase64String([1, 2, 3, 4]))));
        });
        var provider = CreateProvider(handler, ValidSettings());

        var outcome = await provider.GenerateThumbnailAsync(Request(3), Options, CancellationToken.None);

        Assert.True(outcome.IsSuccess);
        var result = outcome.Value!;
        Assert.Equal(3, result.Candidates.Count);
        Assert.Equal(3, handler.RequestCount);
        Assert.Equal(["candidate-1", "candidate-2", "candidate-3"], result.Candidates.Select(candidate => candidate.CandidateKey));
        Assert.All(result.Candidates, candidate =>
        {
            Assert.Equal("image/png", candidate.ContentType);
            Assert.Equal(4, candidate.Content.Length);
        });
    }

    [Fact]
    public async Task GenerateThumbnailAsync_WhenResponseHasNoImageData_FailsWithValidationCategory()
    {
        var handler = new FakeProviderHttpMessageHandler((_, _) => Task.FromResult(JsonResponse(new { data = Array.Empty<object>() })));
        var provider = CreateProvider(handler, ValidSettings());

        var outcome = await provider.GenerateThumbnailAsync(Request(1), Options, CancellationToken.None);

        Assert.False(outcome.IsSuccess);
        Assert.Equal(ProviderFailureCategory.Validation, outcome.Failure!.Category);
    }

    [Fact]
    public async Task GenerateThumbnailAsync_WhenHttpReturnsTooManyRequests_FailsWithRateLimitedCategory()
    {
        var handler = new FakeProviderHttpMessageHandler((_, _) =>
        {
            var response = new HttpResponseMessage(HttpStatusCode.TooManyRequests);
            response.Headers.Add("Retry-After", "5");
            return Task.FromResult(response);
        });
        var provider = CreateProvider(handler, ValidSettings());

        var outcome = await provider.GenerateThumbnailAsync(Request(1), Options, CancellationToken.None);

        Assert.False(outcome.IsSuccess);
        Assert.Equal(ProviderFailureCategory.RateLimited, outcome.Failure!.Category);
    }

    [Fact]
    public async Task GenerateThumbnailAsync_WhenHttpReturnsUnauthorized_FailsWithPermanentCategory()
    {
        var handler = new FakeProviderHttpMessageHandler((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.Unauthorized)));
        var provider = CreateProvider(handler, ValidSettings());

        var outcome = await provider.GenerateThumbnailAsync(Request(1), Options, CancellationToken.None);

        Assert.False(outcome.IsSuccess);
        Assert.Equal(ProviderFailureCategory.Permanent, outcome.Failure!.Category);
    }

    [Fact]
    public async Task GenerateThumbnailAsync_WhenHttpReturnsServerError_FailsWithTransientCategory()
    {
        var handler = new FakeProviderHttpMessageHandler((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.InternalServerError)));
        var provider = CreateProvider(handler, ValidSettings());

        var outcome = await provider.GenerateThumbnailAsync(Request(1), Options, CancellationToken.None);

        Assert.False(outcome.IsSuccess);
        Assert.Equal(ProviderFailureCategory.Transient, outcome.Failure!.Category);
    }

    private static AzureOpenAiThumbnailProvider CreateProvider(HttpMessageHandler handler, AzureOpenAiProviderSettings settings)
    {
        var httpClient = new HttpClient(handler) { BaseAddress = new Uri("https://fake.openai.azure.com") };
        return new AzureOpenAiThumbnailProvider(httpClient, settings);
    }

    private static AzureOpenAiProviderSettings ValidSettings() =>
        new("https://fake.openai.azure.com", "fake-api-key", "gpt-4o-fake", ImageDeployment: "dalle3-fake");

    private static ThumbnailGenerationRequest Request(int candidateCount) => new()
    {
        Title = "How rainbows form",
        ScriptHook = "A rainbow is not an object.",
        VisualIdentityGuidance = "Clean, high-contrast diagrams",
        ThumbnailStyle = "Bold text overlay",
        CandidateCount = candidateCount
    };

    private static object ImageEnvelope(string base64Json) => new
    {
        data = new object[] { new { b64_json = base64Json } }
    };

    private static HttpResponseMessage JsonResponse(object body)
    {
        var json = JsonSerializer.Serialize(body);
        return new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json")
        };
    }
}
