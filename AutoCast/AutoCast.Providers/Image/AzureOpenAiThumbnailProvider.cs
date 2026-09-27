using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using AutoCast.Domain.Artifacts;
using AutoCast.Providers.Common;
using AutoCast.Providers.Llm;

namespace AutoCast.Providers.Image;

/// <summary>
/// <see cref="IThumbnailProvider"/> adapter for Azure OpenAI's DALL-E 3 image-generation deployment
/// (DISC-01). Shares <see cref="AzureOpenAiProviderSettings"/> with <c>AzureOpenAiLlmProvider</c> (the
/// same Azure OpenAI resource, a different deployment) but calls the images endpoint rather than chat
/// completions, so it does not reuse <c>AzureOpenAiChatCompletionClient</c> - that client's request
/// and response shapes are chat-specific.
/// </summary>
/// <remarks>
/// <para>
/// <b>One candidate per call.</b> The DALL-E 3 deployment only supports <c>n = 1</c> per request
/// (unlike DALL-E 2), so <see cref="ThumbnailGenerationRequest.CandidateCount"/> candidates are
/// produced via that many sequential calls, each recorded as its own <see cref="ThumbnailCandidateResult"/>.
/// </para>
/// <para>
/// <b>Invalid output fails explicitly (TASK-META-01).</b> A zero candidate count, an empty response
/// image payload, or a response carrying no image data at all raises
/// <see cref="ArtifactContractException"/>, which <see cref="ProviderCallExecutor"/> already
/// translates into a <see cref="ProviderFailureCategory.Validation"/> outcome - never a fabricated
/// success.
/// </para>
/// </remarks>
public sealed class AzureOpenAiThumbnailProvider : IThumbnailProvider
{
    /// <summary>The provider name recorded on every outcome and failure produced by this adapter.</summary>
    public const string ProviderName = "AzureOpenAI-DallE3";

    /// <summary>
    /// The prompt version recorded (via logging, at the calling job) on generated thumbnail
    /// candidates. Bump this whenever the prompt-composition instructions below change in a way that
    /// could shift the distribution of generated images enough to matter for later comparison.
    /// </summary>
    public const string ThumbnailPromptVersion = "thumbnail-v1";

    private const string ImageSize = "1792x1024";

    private readonly HttpClient _httpClient;
    private readonly AzureOpenAiProviderSettings _settings;

    /// <summary>Creates an <see cref="AzureOpenAiThumbnailProvider"/>.</summary>
    /// <param name="httpClient">
    /// The HTTP client used to call the Azure OpenAI REST API. Contract tests inject one built on a
    /// fake <see cref="HttpMessageHandler"/> returning canned JSON, per DISC-01 - no live credentials
    /// or network access is required to exercise this adapter.
    /// </param>
    /// <param name="settings">The resolved, non-secret-logging Azure OpenAI configuration.</param>
    public AzureOpenAiThumbnailProvider(HttpClient httpClient, AzureOpenAiProviderSettings settings)
    {
        ArgumentNullException.ThrowIfNull(httpClient);
        ArgumentNullException.ThrowIfNull(settings);
        _httpClient = httpClient;
        _settings = settings;
    }

    /// <inheritdoc />
    public Task<ProviderOutcome<ThumbnailGenerationResult>> GenerateThumbnailAsync(
        ThumbnailGenerationRequest request,
        ProviderCallOptions options,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(options);

        if (!_settings.IsImageConfigured)
        {
            return Task.FromResult(ProviderOutcome<ThumbnailGenerationResult>.Failed(ProviderFailure.Create(
                ProviderFailureCategory.Configuration,
                ProviderName,
                "Azure OpenAI image generation is not configured (Providers:AzureOpenAI:Endpoint/ApiKey/ImageDeployment). See DISC-01.",
                options.CorrelationId,
                DateTimeOffset.UtcNow)));
        }

        if (request.CandidateCount <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(request), "At least one thumbnail candidate must be requested.");
        }

        return RunAsync(request, options, cancellationToken);
    }

    private async Task<ProviderOutcome<ThumbnailGenerationResult>> RunAsync(
        ThumbnailGenerationRequest request, ProviderCallOptions options, CancellationToken cancellationToken)
    {
        try
        {
            return await ProviderCallExecutor.ExecuteAsync(
                ProviderName,
                options,
                async linkedToken =>
                {
                    var prompt = BuildPrompt(request);
                    var candidates = new List<ThumbnailCandidateResult>(request.CandidateCount);
                    for (var index = 1; index <= request.CandidateCount; index++)
                    {
                        candidates.Add(await GenerateOneAsync(prompt, index, linkedToken).ConfigureAwait(false));
                    }

                    if (candidates.Count == 0)
                    {
                        throw new ArtifactContractException(["Azure OpenAI returned no thumbnail candidates."]);
                    }

                    return new ThumbnailGenerationResult { Candidates = candidates };
                },
                cancellationToken).ConfigureAwait(false);
        }
        catch (AzureOpenAiImageHttpException exception)
        {
            return ProviderOutcome<ThumbnailGenerationResult>.Failed(ProviderFailure.Create(
                exception.Category,
                ProviderName,
                exception.Message,
                options.CorrelationId,
                DateTimeOffset.UtcNow,
                exception.RetryAfter));
        }
    }

    private static string BuildPrompt(ThumbnailGenerationRequest request) =>
        $"Create a YouTube video thumbnail in the style '{request.ThumbnailStyle}'. " +
        $"Video title: \"{request.Title}\". Core promise/hook: \"{request.ScriptHook}\". " +
        $"Channel visual identity guidance: {request.VisualIdentityGuidance}. " +
        "No spelling mistakes; leave clean space for a title overlay.";

    private async Task<ThumbnailCandidateResult> GenerateOneAsync(string prompt, int index, CancellationToken cancellationToken)
    {
        var requestUri =
            $"openai/deployments/{Uri.EscapeDataString(_settings.ImageDeployment!)}/images/generations" +
            $"?api-version={Uri.EscapeDataString(_settings.ApiVersion)}";

        using var httpRequest = new HttpRequestMessage(HttpMethod.Post, requestUri);
        httpRequest.Headers.TryAddWithoutValidation("api-key", _settings.ApiKey);
        httpRequest.Content = JsonContent.Create(new ImageGenerationRequestDto(prompt, 1, ImageSize, "b64_json"));

        using var response = await _httpClient.SendAsync(httpRequest, cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            throw await BuildHttpExceptionAsync(response, _settings.ApiKey, cancellationToken).ConfigureAwait(false);
        }

        var body = await response.Content
            .ReadFromJsonAsync<ImageGenerationResponseDto>(JsonOptions, cancellationToken)
            .ConfigureAwait(false);
        var base64 = body?.Data?.FirstOrDefault()?.Base64Json;
        if (string.IsNullOrWhiteSpace(base64))
        {
            throw new ArtifactContractException(["Azure OpenAI returned no image data for a thumbnail candidate."]);
        }

        byte[] content;
        try
        {
            content = Convert.FromBase64String(base64);
        }
        catch (FormatException)
        {
            throw new ArtifactContractException(["Azure OpenAI returned an invalid base64 image payload."]);
        }

        if (content.Length == 0)
        {
            throw new ArtifactContractException(["Azure OpenAI returned an empty thumbnail image payload."]);
        }

        return new ThumbnailCandidateResult
        {
            CandidateKey = $"candidate-{index}",
            Content = content,
            ContentType = "image/png"
        };
    }

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private static async Task<AzureOpenAiImageHttpException> BuildHttpExceptionAsync(
        HttpResponseMessage response, string? apiKey, CancellationToken cancellationToken)
    {
        var body = await SafeReadBodyAsync(response, cancellationToken).ConfigureAwait(false);
        var statusCode = (int)response.StatusCode;

        if (response.StatusCode == HttpStatusCode.TooManyRequests)
        {
            return new AzureOpenAiImageHttpException(
                ProviderFailureCategory.RateLimited,
                $"Azure OpenAI rejected the image call with HTTP {statusCode} (rate limited).",
                response.Headers.RetryAfter is { } retryAfter ? ResolveRetryAfter(retryAfter) : null);
        }

        if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
        {
            return new AzureOpenAiImageHttpException(
                ProviderFailureCategory.Permanent,
                $"Azure OpenAI rejected the image call with HTTP {statusCode} (authorization failed).",
                null);
        }

        if (statusCode >= 500)
        {
            return new AzureOpenAiImageHttpException(
                ProviderFailureCategory.Transient,
                $"Azure OpenAI returned a transient HTTP {statusCode} error for the image call.",
                null);
        }

        // A size-bounded excerpt only: never the full response body (NFR-SEC-01). The configured API
        // key is also redacted from the excerpt itself, on top of the generic SecretRedactor
        // patterns ProviderFailure.Create applies (TASK-OBS-06).
        var excerpt = body.Length > 256 ? body[..256] : body;
        var redactedExcerpt = SecretRedactor.RedactKnownSecrets(excerpt, apiKey);
        return new AzureOpenAiImageHttpException(
            ProviderFailureCategory.Validation,
            $"Azure OpenAI rejected the image call with HTTP {statusCode}: {redactedExcerpt}",
            null);
    }

    private static async Task<string> SafeReadBodyAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        try
        {
            return await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception)
        {
            return string.Empty;
        }
    }

    private static TimeSpan? ResolveRetryAfter(RetryConditionHeaderValue retryAfter) =>
        retryAfter.Delta ?? (retryAfter.Date is { } date ? date - DateTimeOffset.UtcNow : null);

    private sealed record ImageGenerationRequestDto(
        [property: JsonPropertyName("prompt")] string Prompt,
        [property: JsonPropertyName("n")] int N,
        [property: JsonPropertyName("size")] string Size,
        [property: JsonPropertyName("response_format")] string ResponseFormat);

    private sealed record ImageGenerationResponseDto(
        [property: JsonPropertyName("data")] IReadOnlyList<ImageDataDto>? Data);

    private sealed record ImageDataDto(
        [property: JsonPropertyName("b64_json")] string? Base64Json);
}

/// <summary>An HTTP-level failure calling Azure OpenAI's image endpoint, categorized for <see cref="ProviderFailure"/>.</summary>
internal sealed class AzureOpenAiImageHttpException(ProviderFailureCategory category, string message, TimeSpan? retryAfter)
    : Exception(message)
{
    public ProviderFailureCategory Category { get; } = category;
    public TimeSpan? RetryAfter { get; } = retryAfter;
}
