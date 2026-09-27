using System.Net;
using AutoCast.Providers.Common;
using AutoCast.Providers.Voice;
using AutoCast.Tests.Support.Fakes;

namespace AutoCast.Tests.Providers;

/// <summary>
/// Contract tests for <see cref="AzureSpeechVoiceProvider"/> using a fake <see cref="HttpMessageHandler"/>
/// with canned responses (DISC-01) - no live credentials or network access.
/// </summary>
public sealed class AzureSpeechVoiceProviderTests
{
    private static readonly ProviderCallOptions Options = ProviderCallOptions.Create(TimeSpan.FromSeconds(5));

    [Fact]
    public async Task GenerateNarrationAsync_WhenNotConfigured_FailsClosedWithoutCallingHttp()
    {
        var handler = new FakeHttpMessageHandler(_ => throw new InvalidOperationException("Should not be called."));
        var provider = CreateProvider(handler, new AzureSpeechProviderSettings(null, null));

        var outcome = await provider.GenerateNarrationAsync(Request(), Options, CancellationToken.None);

        Assert.False(outcome.IsSuccess);
        Assert.Equal(ProviderFailureCategory.Configuration, outcome.Failure!.Category);
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task GenerateNarrationAsync_WhenSynthesisSucceeds_ReturnsAudioWithEstimatedDuration()
    {
        var audioBytes = new byte[16_000]; // 16,000 bytes * 8 bits / 128,000 bps = 1 second.
        string? capturedBody = null;
        var handler = new FakeHttpMessageHandler(request =>
        {
            Assert.Equal("cognitiveservices/v1", request.RequestUri!.AbsolutePath.TrimStart('/'));
            Assert.Equal("audio-16khz-128kbitrate-mono-mp3", request.Headers.GetValues("X-Microsoft-OutputFormat").Single());
            Assert.Equal("fake-key", request.Headers.GetValues("Ocp-Apim-Subscription-Key").Single());
            capturedBody = request.Content!.ReadAsStringAsync().GetAwaiter().GetResult();
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new ByteArrayContent(audioBytes)
            };
        });
        var provider = CreateProvider(handler, ValidSettings());

        var outcome = await provider.GenerateNarrationAsync(Request(), Options, CancellationToken.None);

        Assert.True(outcome.IsSuccess);
        var result = outcome.Value!;
        Assert.Equal(audioBytes.Length, result.AudioContent.Length);
        Assert.Equal("audio/mpeg", result.ContentType);
        Assert.Equal(TimeSpan.FromSeconds(1), result.Duration);
        Assert.Equal("en-US-JennyNeural", result.VoiceId);

        Assert.Contains("<voice name=\"en-US-JennyNeural\">", capturedBody, StringComparison.Ordinal);
        Assert.Contains("Hello &amp; welcome.", capturedBody, StringComparison.Ordinal);
    }

    [Fact]
    public async Task GenerateNarrationAsync_WhenResponseIsEmpty_FailsWithValidationCategory()
    {
        var handler = new FakeHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new ByteArrayContent([])
        });
        var provider = CreateProvider(handler, ValidSettings());

        var outcome = await provider.GenerateNarrationAsync(Request(), Options, CancellationToken.None);

        Assert.False(outcome.IsSuccess);
        Assert.Equal(ProviderFailureCategory.Validation, outcome.Failure!.Category);
    }

    [Fact]
    public async Task GenerateNarrationAsync_WhenHttpReturnsTooManyRequests_FailsWithRateLimitedCategory()
    {
        var handler = new FakeHttpMessageHandler(_ =>
        {
            var response = new HttpResponseMessage(HttpStatusCode.TooManyRequests);
            response.Headers.Add("Retry-After", "5");
            return response;
        });
        var provider = CreateProvider(handler, ValidSettings());

        var outcome = await provider.GenerateNarrationAsync(Request(), Options, CancellationToken.None);

        Assert.False(outcome.IsSuccess);
        Assert.Equal(ProviderFailureCategory.RateLimited, outcome.Failure!.Category);
        Assert.True(outcome.Failure.IsRetryable);
    }

    [Fact]
    public async Task GenerateNarrationAsync_WhenHttpReturnsUnauthorized_FailsWithPermanentCategory()
    {
        var handler = new FakeHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.Unauthorized));
        var provider = CreateProvider(handler, ValidSettings());

        var outcome = await provider.GenerateNarrationAsync(Request(), Options, CancellationToken.None);

        Assert.False(outcome.IsSuccess);
        Assert.Equal(ProviderFailureCategory.Permanent, outcome.Failure!.Category);
        Assert.False(outcome.Failure.IsRetryable);

        var failureMessage = outcome.Failure.Message;
        Assert.DoesNotContain("fake-key", failureMessage, StringComparison.Ordinal);
    }

    [Fact]
    public async Task GenerateNarrationAsync_WhenHttpReturnsServerError_FailsWithTransientCategory()
    {
        var handler = new FakeHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.InternalServerError));
        var provider = CreateProvider(handler, ValidSettings());

        var outcome = await provider.GenerateNarrationAsync(Request(), Options, CancellationToken.None);

        Assert.False(outcome.IsSuccess);
        Assert.Equal(ProviderFailureCategory.Transient, outcome.Failure!.Category);
    }

    [Fact]
    public async Task GenerateNarrationAsync_WhenCallExceedsTimeout_FailsWithTransientCategory()
    {
        var handler = new SlowHttpMessageHandler(TimeSpan.FromSeconds(5));
        var provider = CreateProvider(handler, ValidSettings());
        var shortTimeoutOptions = ProviderCallOptions.Create(TimeSpan.FromMilliseconds(20));

        var outcome = await provider.GenerateNarrationAsync(Request(), shortTimeoutOptions, CancellationToken.None);

        Assert.False(outcome.IsSuccess);
        Assert.Equal(ProviderFailureCategory.Transient, outcome.Failure!.Category);
    }

    private static AzureSpeechVoiceProvider CreateProvider(HttpMessageHandler handler, AzureSpeechProviderSettings settings)
    {
        var httpClient = new HttpClient(handler) { BaseAddress = new Uri("https://fake.tts.speech.microsoft.com") };
        return new AzureSpeechVoiceProvider(httpClient, settings);
    }

    private static AzureSpeechProviderSettings ValidSettings() => new("fake-region", "fake-key");

    private static NarrationRequest Request() => new()
    {
        ScriptText = "Hello & welcome.",
        VoiceId = "en-US-JennyNeural"
    };

    private sealed class SlowHttpMessageHandler(TimeSpan delay) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            await Task.Delay(delay, cancellationToken);
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent([1, 2, 3]) };
        }
    }
}
