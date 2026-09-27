using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using AutoCast.Domain.Artifacts;
using AutoCast.Providers.Common;

namespace AutoCast.Providers.Llm;

/// <summary>
/// Shared Azure OpenAI chat-completions calling logic (HTTP request/response shape, configuration
/// fail-closed check, HTTP-status-to-<see cref="ProviderFailureCategory"/> mapping, and JSON-mode
/// completion parsing) reused by every adapter built on the same Azure OpenAI deployment per DISC-01
/// (<see cref="AzureOpenAiLlmProvider"/> and <c>AzureOpenAiResearchProvider</c>), so the two adapters
/// do not duplicate this plumbing.
/// </summary>
internal sealed class AzureOpenAiChatCompletionClient
{
    private static readonly JsonSerializerOptions CompletionJsonOptions = new(JsonSerializerDefaults.Web);

    private readonly HttpClient _httpClient;
    private readonly AzureOpenAiProviderSettings _settings;

    public AzureOpenAiChatCompletionClient(HttpClient httpClient, AzureOpenAiProviderSettings settings)
    {
        ArgumentNullException.ThrowIfNull(httpClient);
        ArgumentNullException.ThrowIfNull(settings);
        _httpClient = httpClient;
        _settings = settings;
    }

    /// <summary>The chat deployment name, used as the <c>Model</c> recorded on generated provenance.</summary>
    public string? ChatDeployment => _settings.ChatDeployment;

    /// <summary>
    /// Runs <paramref name="operation"/> through <see cref="ProviderCallExecutor"/> after checking
    /// that Azure OpenAI is configured, mapping any <see cref="AzureOpenAiHttpException"/> the
    /// operation throws into a categorized <see cref="ProviderOutcome{TValue}.Failed"/> result.
    /// </summary>
    public async Task<ProviderOutcome<TValue>> ExecuteAsync<TValue>(
        string providerName,
        ProviderCallOptions options,
        Func<CancellationToken, Task<TValue>> operation,
        CancellationToken cancellationToken)
    {
        if (!_settings.IsConfigured)
        {
            return ProviderOutcome<TValue>.Failed(ProviderFailure.Create(
                ProviderFailureCategory.Configuration,
                providerName,
                "Azure OpenAI is not configured (Providers:AzureOpenAI:Endpoint/ApiKey/ChatDeployment). See DISC-01.",
                options.CorrelationId,
                DateTimeOffset.UtcNow));
        }

        try
        {
            return await ProviderCallExecutor.ExecuteAsync(providerName, options, operation, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (AzureOpenAiHttpException exception)
        {
            return ProviderOutcome<TValue>.Failed(ProviderFailure.Create(
                exception.Category,
                providerName,
                exception.Message,
                options.CorrelationId,
                DateTimeOffset.UtcNow,
                exception.RetryAfter));
        }
    }

    /// <summary>
    /// Calls the chat-completions endpoint in JSON mode and returns the raw JSON content of the
    /// model's reply.
    /// </summary>
    /// <exception cref="AzureOpenAiHttpException">The HTTP call did not succeed.</exception>
    /// <exception cref="ArtifactContractException">The response carried no completion content.</exception>
    public async Task<string> CompleteAsync(string systemPrompt, string userPrompt, CancellationToken cancellationToken)
    {
        var requestUri =
            $"openai/deployments/{Uri.EscapeDataString(_settings.ChatDeployment!)}/chat/completions" +
            $"?api-version={Uri.EscapeDataString(_settings.ApiVersion)}";

        using var httpRequest = new HttpRequestMessage(HttpMethod.Post, requestUri);
        httpRequest.Headers.TryAddWithoutValidation("api-key", _settings.ApiKey);
        httpRequest.Content = JsonContent.Create(new ChatCompletionRequestDto(
            [
                new ChatMessageDto("system", systemPrompt),
                new ChatMessageDto("user", userPrompt)
            ],
            new ChatResponseFormatDto("json_object"),
            Temperature: 0.4));

        using var response = await _httpClient.SendAsync(httpRequest, cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            throw await BuildHttpExceptionAsync(response, _settings.ApiKey, cancellationToken).ConfigureAwait(false);
        }

        var completion = await response.Content
            .ReadFromJsonAsync<ChatCompletionResponseDto>(CompletionJsonOptions, cancellationToken)
            .ConfigureAwait(false);
        var messageContent = completion?.Choices?.FirstOrDefault()?.Message?.Content;
        if (string.IsNullOrWhiteSpace(messageContent))
        {
            throw new ArtifactContractException(["The language model response contained no completion content."]);
        }

        return messageContent;
    }

    /// <summary>Deserializes a model completion's JSON content into <typeparamref name="TDto"/>.</summary>
    /// <exception cref="ArtifactContractException">The content was not valid, non-empty JSON.</exception>
    public static TDto ParseCompletion<TDto>(string json)
    {
        try
        {
            var dto = JsonSerializer.Deserialize<TDto>(json, CompletionJsonOptions);
            return dto ?? throw new ArtifactContractException(["The language model response was an empty JSON payload."]);
        }
        catch (JsonException exception)
        {
            throw new ArtifactContractException([$"The language model response was not valid JSON: {exception.Message}"]);
        }
    }

    private static async Task<AzureOpenAiHttpException> BuildHttpExceptionAsync(
        HttpResponseMessage response, string? apiKey, CancellationToken cancellationToken)
    {
        var body = await SafeReadBodyAsync(response, cancellationToken).ConfigureAwait(false);
        var statusCode = (int)response.StatusCode;

        if (response.StatusCode == HttpStatusCode.TooManyRequests)
        {
            return new AzureOpenAiHttpException(
                ProviderFailureCategory.RateLimited,
                $"Azure OpenAI rejected the call with HTTP {statusCode} (rate limited).",
                response.Headers.RetryAfter is { } retryAfter ? ResolveRetryAfter(retryAfter) : null);
        }

        if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
        {
            return new AzureOpenAiHttpException(
                ProviderFailureCategory.Permanent,
                $"Azure OpenAI rejected the call with HTTP {statusCode} (authorization failed).",
                null);
        }

        if (statusCode is >= 500)
        {
            return new AzureOpenAiHttpException(
                ProviderFailureCategory.Transient,
                $"Azure OpenAI returned a transient HTTP {statusCode} error.",
                null);
        }

        // A size-bounded excerpt only: never the full response body, which could echo request
        // content back (NFR-SEC-01). The configured API key is redacted from the excerpt on top of
        // the generic SecretRedactor patterns ProviderFailure.Create itself applies, since a
        // malformed/rejected request is exactly the case where an upstream error message might quote
        // the credential it rejected.
        var excerpt = body.Length > 256 ? body[..256] : body;
        var redactedExcerpt = SecretRedactor.RedactKnownSecrets(excerpt, apiKey);
        return new AzureOpenAiHttpException(
            ProviderFailureCategory.Validation,
            $"Azure OpenAI rejected the call with HTTP {statusCode}: {redactedExcerpt}",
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

    private sealed record ChatMessageDto(
        [property: JsonPropertyName("role")] string Role,
        [property: JsonPropertyName("content")] string Content);

    private sealed record ChatResponseFormatDto(
        [property: JsonPropertyName("type")] string Type);

    private sealed record ChatCompletionRequestDto(
        [property: JsonPropertyName("messages")] IReadOnlyList<ChatMessageDto> Messages,
        [property: JsonPropertyName("response_format")] ChatResponseFormatDto ResponseFormat,
        [property: JsonPropertyName("temperature")] double Temperature);

    private sealed record ChatCompletionResponseDto(
        [property: JsonPropertyName("choices")] IReadOnlyList<ChatChoiceDto>? Choices);

    private sealed record ChatChoiceDto(
        [property: JsonPropertyName("message")] ChatResponseMessageDto? Message);

    private sealed record ChatResponseMessageDto(
        [property: JsonPropertyName("content")] string? Content);
}

/// <summary>An HTTP-level failure calling Azure OpenAI, categorized for <see cref="ProviderFailure"/>.</summary>
internal sealed class AzureOpenAiHttpException(ProviderFailureCategory category, string message, TimeSpan? retryAfter)
    : Exception(message)
{
    public ProviderFailureCategory Category { get; } = category;
    public TimeSpan? RetryAfter { get; } = retryAfter;
}
