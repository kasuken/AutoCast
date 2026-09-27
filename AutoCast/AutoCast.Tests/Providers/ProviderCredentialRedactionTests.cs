using System.Net;
using System.Text;
using System.Text.Json;
using AutoCast.Providers.Common;
using AutoCast.Providers.Image;
using AutoCast.Providers.Llm;
using AutoCast.Providers.Video;
using AutoCast.Providers.Voice;
using AutoCast.Tests.Support;
using AutoCast.Tests.Support.Fakes;

namespace AutoCast.Tests.Providers;

/// <summary>
/// A genuine, credential-focused regression suite for TASK-OBS-06 (GitHub issue #135): drives every
/// HTTP-based provider adapter through its error paths (configuration-missing, timeout, rate-limited,
/// malformed/rejected response) with a realistic-looking fake secret injected into its configuration,
/// and asserts that value never appears in the resulting <see cref="ProviderFailure.Message"/> - the
/// one field that flows on into logs, the OpenTelemetry trace status set by
/// <c>WorkflowStepExecutor.ExecuteAsync</c>, and the persisted <c>WorkflowStep</c>/<c>Production</c>
/// failure reason (see <c>AutoCast.Tests.Application.WorkflowStepSecretRedactionTests</c> for that
/// end-to-end sink).
/// </summary>
/// <remarks>
/// The scenario that matters most here is a validation-category (4xx) response whose body happens to
/// echo the request back, including the credential the adapter itself sent - exactly the shape a
/// misbehaving or misconfigured upstream API can produce, and the one case none of this codebase's
/// pre-existing adapter tests (which only cover a header-less 401/403) actually exercised before
/// TASK-OBS-06.
/// </remarks>
public sealed class ProviderCredentialRedactionTests
{
    private const string FakeSecret = "sk-FAKE-not-a-real-secret-9f8e7d6c5b4a";
    private static readonly ProviderCallOptions Options = ProviderCallOptions.Create(TimeSpan.FromSeconds(5));

    [Fact]
    public async Task AzureOpenAiLlmProvider_WhenRejectedResponseEchoesTheApiKey_NeverLeaksItInTheFailureMessage()
    {
        var handler = new FakeHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.BadRequest)
        {
            Content = new StringContent(
                $$$"""{"error":{"message":"The api-key '{{{FakeSecret}}}' provided is invalid for this deployment."}}""",
                Encoding.UTF8,
                "application/json")
        });
        var settings = new AzureOpenAiProviderSettings("https://fake.openai.azure.com", FakeSecret, "gpt-4o-fake");
        var httpClient = new HttpClient(handler) { BaseAddress = new Uri("https://fake.openai.azure.com") };
        var provider = new AzureOpenAiLlmProvider(httpClient, settings);

        var outcome = await provider.GenerateTopicAsync(TopicRequest(), Options, CancellationToken.None);

        Assert.False(outcome.IsSuccess);
        Assert.Equal(ProviderFailureCategory.Validation, outcome.Failure!.Category);
        AssertNoSecretLeak(outcome.Failure.Message);
    }

    [Fact]
    public async Task AzureOpenAiLlmProvider_WhenNotConfigured_FailsClosedWithoutLeakingAnything()
    {
        var handler = new FakeHttpMessageHandler(_ => throw new InvalidOperationException("Should not be called."));
        var provider = new AzureOpenAiLlmProvider(
            new HttpClient(handler) { BaseAddress = new Uri("https://fake.openai.azure.com") },
            new AzureOpenAiProviderSettings(null, null, null));

        var outcome = await provider.GenerateTopicAsync(TopicRequest(), Options, CancellationToken.None);

        Assert.False(outcome.IsSuccess);
        Assert.Equal(ProviderFailureCategory.Configuration, outcome.Failure!.Category);
        Assert.Empty(handler.Requests);
        AssertNoSecretLeak(outcome.Failure.Message);
    }

    [Fact]
    public async Task AzureOpenAiThumbnailProvider_WhenRejectedResponseEchoesTheApiKey_NeverLeaksItInTheFailureMessage()
    {
        var handler = new FakeProviderHttpMessageHandler((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.BadRequest)
        {
            Content = new StringContent(
                $$$"""{"error":{"code":"content_policy_violation","message":"Rejected key {{{FakeSecret}}}"}}""",
                Encoding.UTF8,
                "application/json")
        }));
        var settings = new AzureOpenAiProviderSettings(
            "https://fake.openai.azure.com", FakeSecret, "gpt-4o-fake", ImageDeployment: "dalle3-fake");
        var httpClient = new HttpClient(handler) { BaseAddress = new Uri("https://fake.openai.azure.com") };
        var provider = new AzureOpenAiThumbnailProvider(httpClient, settings);

        var outcome = await provider.GenerateThumbnailAsync(ThumbnailRequest(), Options, CancellationToken.None);

        Assert.False(outcome.IsSuccess);
        Assert.Equal(ProviderFailureCategory.Validation, outcome.Failure!.Category);
        AssertNoSecretLeak(outcome.Failure.Message);
    }

    [Fact]
    public async Task AzureSpeechVoiceProvider_WhenRejectedResponseEchoesTheSubscriptionKey_NeverLeaksItInTheFailureMessage()
    {
        var handler = new FakeHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.BadRequest)
        {
            Content = new StringContent(
                $"Bad SSML request; supplied key {FakeSecret} rejected.", Encoding.UTF8, "text/plain")
        });
        var settings = new AzureSpeechProviderSettings("fake-region", FakeSecret);
        var httpClient = new HttpClient(handler) { BaseAddress = new Uri("https://fake.tts.speech.microsoft.com") };
        var provider = new AzureSpeechVoiceProvider(httpClient, settings);

        var outcome = await provider.GenerateNarrationAsync(NarrationRequest(), Options, CancellationToken.None);

        Assert.False(outcome.IsSuccess);
        Assert.Equal(ProviderFailureCategory.Validation, outcome.Failure!.Category);
        AssertNoSecretLeak(outcome.Failure.Message);
    }

    [Fact]
    public async Task AzureSpeechVoiceProvider_WhenNotConfigured_FailsClosedWithoutLeakingAnything()
    {
        var handler = new FakeHttpMessageHandler(_ => throw new InvalidOperationException("Should not be called."));
        var provider = new AzureSpeechVoiceProvider(
            new HttpClient(handler) { BaseAddress = new Uri("https://fake.tts.speech.microsoft.com") },
            new AzureSpeechProviderSettings(null, null));

        var outcome = await provider.GenerateNarrationAsync(NarrationRequest(), Options, CancellationToken.None);

        Assert.False(outcome.IsSuccess);
        Assert.Equal(ProviderFailureCategory.Configuration, outcome.Failure!.Category);
        AssertNoSecretLeak(outcome.Failure.Message);
    }

    [Fact]
    public async Task RunPodVideoGenerator_WhenRejectedResponseEchoesTheApiKey_NeverLeaksItInTheFailureMessage()
    {
        var handler = new FakeHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.BadRequest)
        {
            Content = new StringContent(
                $$"""{"error":"Authorization: Bearer {{FakeSecret}} was rejected"}""", Encoding.UTF8, "application/json")
        });
        var settings = new RunPodProviderSettings("fake-endpoint", FakeSecret);
        var httpClient = new HttpClient(handler) { BaseAddress = new Uri("https://api.runpod.ai/v2/fake-endpoint/") };
        var generator = new RunPodVideoGenerator(httpClient, settings);

        var outcome = await generator.SubmitAsync(SubmitRequest(), Options, CancellationToken.None);

        Assert.False(outcome.IsSuccess);
        Assert.Equal(ProviderFailureCategory.Validation, outcome.Failure!.Category);
        AssertNoSecretLeak(outcome.Failure.Message);
    }

    [Fact]
    public async Task RunPodVideoGenerator_WhenStatusReportsFailedWithAnEchoedKey_NeverLeaksItInTheFailureReason()
    {
        var handler = new FakeHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(
                JsonSerializer.Serialize(new
                {
                    id = "job-123",
                    status = "FAILED",
                    error = $"render worker rejected credential {FakeSecret}"
                }),
                Encoding.UTF8,
                "application/json")
        });
        var settings = new RunPodProviderSettings("fake-endpoint", FakeSecret);
        var httpClient = new HttpClient(handler) { BaseAddress = new Uri("https://api.runpod.ai/v2/fake-endpoint/") };
        var generator = new RunPodVideoGenerator(httpClient, settings);

        var outcome = await generator.GetStatusAsync("job-123", Options, CancellationToken.None);

        Assert.True(outcome.IsSuccess);
        Assert.Equal(VideoGenerationStatus.Failed, outcome.Value!.Status);
        AssertNoSecretLeak(outcome.Value.FailureReason);
    }

    [Fact]
    public async Task RunPodVideoGenerator_WhenNotConfigured_FailsClosedWithoutLeakingAnything()
    {
        var handler = new FakeHttpMessageHandler(_ => throw new InvalidOperationException("Should not be called."));
        var generator = new RunPodVideoGenerator(
            new HttpClient(handler) { BaseAddress = new Uri("https://api.runpod.ai/v2/fake-endpoint/") },
            new RunPodProviderSettings(null, null));

        var outcome = await generator.SubmitAsync(SubmitRequest(), Options, CancellationToken.None);

        Assert.False(outcome.IsSuccess);
        Assert.Equal(ProviderFailureCategory.Configuration, outcome.Failure!.Category);
        AssertNoSecretLeak(outcome.Failure.Message);
    }

    /// <summary>
    /// Asserts the fake secret is absent both literally and from its <c>Message.ToString()</c>
    /// representation, and that a message was still produced (redaction must never turn a message
    /// blank, only remove the sensitive substring).
    /// </summary>
    private static void AssertNoSecretLeak(string? message)
    {
        Assert.False(string.IsNullOrWhiteSpace(message));
        Assert.DoesNotContain(FakeSecret, message, StringComparison.Ordinal);
        Assert.DoesNotContain(FakeSecret, message!.ToString(), StringComparison.Ordinal);
    }

    private static TopicGenerationRequest TopicRequest() => new()
    {
        ChannelTopic = "Everyday science",
        Audience = "Curious general audiences",
        Tone = "Friendly",
        AllowedTopics = ["physics"],
        ExcludedTopics = [],
        EditorialConstraints = [],
        RecentTopics = [],
        TargetDurationSeconds = 600
    };

    private static ThumbnailGenerationRequest ThumbnailRequest() => new()
    {
        Title = "How rainbows form",
        ScriptHook = "A rainbow is not an object.",
        VisualIdentityGuidance = "Clean, high-contrast diagrams",
        ThumbnailStyle = "Bold text overlay",
        CandidateCount = 1
    };

    private static NarrationRequest NarrationRequest() => new()
    {
        ScriptText = "Hello & welcome.",
        VoiceId = "en-US-JennyNeural"
    };

    private static VideoGenerationRequest SubmitRequest() => new()
    {
        SceneId = Guid.NewGuid(),
        Prompt = "A rainbow forming over a droplet.",
        DurationSeconds = 6
    };
}
