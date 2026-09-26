using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using AutoCast.Domain.Artifacts;
using AutoCast.Domain.Enums;
using AutoCast.Providers.Common;

namespace AutoCast.Providers.Llm;

/// <summary>
/// <see cref="ILLMProvider"/> adapter for Azure OpenAI chat completions with JSON-mode structured
/// output (DISC-01). Every call is bounded by <see cref="ProviderCallExecutor"/>, resolves its own
/// configuration from an injected <see cref="AzureOpenAiProviderSettings"/> rather than a global
/// static, and fails closed with a <see cref="ProviderFailureCategory.Configuration"/> outcome when
/// required settings are missing - it never fabricates a success.
/// </summary>
/// <remarks>
/// The prompt only asks the model for the artifact's <em>content</em> fields (topic/angle/...,
/// hook/sections/..., or review findings) - never for identifiers, timestamps, or schema envelope
/// fields, which this adapter fills in itself from trustworthy local state. This mirrors
/// <c>AutoCast.Tests.Support.Fakes.FakeLlmProvider</c>, the deterministic test double every job
/// built against, and keeps a hallucinated GUID or clock value from ever reaching a domain
/// artifact. A response that is not valid JSON, or omits/misuses a required field, surfaces as an
/// <see cref="ArtifactContractException"/>, which <see cref="ProviderCallExecutor"/> already
/// translates into a <see cref="ProviderFailureCategory.Validation"/> outcome.
/// </remarks>
public sealed class AzureOpenAiLlmProvider : ILLMProvider
{
    /// <summary>The provider name recorded on every outcome and failure produced by this adapter.</summary>
    public const string ProviderName = "AzureOpenAI";

    /// <summary>
    /// The prompt version recorded on generated topics. Bump this whenever the topic prompt's
    /// instructions change in a way that could affect existing consumers' expectations of the
    /// output (see the prompt-version compatibility note in this class's remarks).
    /// </summary>
    public const string TopicPromptVersion = "topic-v1";

    /// <summary>The prompt version recorded on generated scripts.</summary>
    public const string ScriptPromptVersion = "script-v1";

    /// <summary>The prompt version recorded on generated script reviews.</summary>
    public const string ReviewPromptVersion = "review-v1";

    private static readonly JsonSerializerOptions CompletionJsonOptions = new(JsonSerializerDefaults.Web);

    private readonly HttpClient _httpClient;
    private readonly AzureOpenAiProviderSettings _settings;

    /// <summary>
    /// Creates an <see cref="AzureOpenAiLlmProvider"/>.
    /// </summary>
    /// <param name="httpClient">
    /// The HTTP client used to call the Azure OpenAI REST API. Contract tests inject one built on a
    /// fake <see cref="HttpMessageHandler"/> returning canned JSON, per DISC-01 - no live credentials
    /// or network access is required to exercise this adapter.
    /// </param>
    /// <param name="settings">The resolved, non-secret-logging Azure OpenAI configuration.</param>
    public AzureOpenAiLlmProvider(HttpClient httpClient, AzureOpenAiProviderSettings settings)
    {
        ArgumentNullException.ThrowIfNull(httpClient);
        ArgumentNullException.ThrowIfNull(settings);
        _httpClient = httpClient;
        _settings = settings;
    }

    /// <inheritdoc />
    public Task<ProviderOutcome<TopicArtifact>> GenerateTopicAsync(
        TopicGenerationRequest request,
        ProviderCallOptions options,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(options);

        return ExecuteAsync(
            options,
            cancellationToken,
            async linkedToken =>
            {
                var systemPrompt =
                    "You are AutoCast's content-planning assistant. Given a channel's profile and " +
                    "editorial constraints, propose exactly one new video topic idea. Respond with a " +
                    "single JSON object with exactly these fields: topic (string), angle (string), " +
                    "targetAudience (string), rationale (string), expectedDurationSeconds (integer). " +
                    "Do not include any other fields, markdown, or commentary.";
                var userPrompt = JsonSerializer.Serialize(new
                {
                    channelTopic = request.ChannelTopic,
                    audience = request.Audience,
                    tone = request.Tone,
                    allowedTopics = request.AllowedTopics,
                    excludedTopics = request.ExcludedTopics,
                    editorialConstraints = request.EditorialConstraints,
                    recentTopics = request.RecentTopics,
                    targetDurationSeconds = request.TargetDurationSeconds
                });

                var content = await CompleteAsync(systemPrompt, userPrompt, linkedToken).ConfigureAwait(false);
                var dto = ParseCompletion<TopicCompletionDto>(content);
                return TopicArtifact.Create(
                    dto.Topic,
                    dto.Angle,
                    dto.TargetAudience,
                    dto.Rationale,
                    dto.ExpectedDurationSeconds,
                    DateTimeOffset.UtcNow,
                    BuildProvenance(TopicPromptVersion),
                    artifactVersion: 1);
            });
    }

    /// <inheritdoc />
    public Task<ProviderOutcome<ScriptArtifact>> GenerateScriptAsync(
        ScriptGenerationRequest request,
        ProviderCallOptions options,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(options);

        return ExecuteAsync(
            options,
            cancellationToken,
            async linkedToken =>
            {
                var systemPrompt =
                    "You are AutoCast's scriptwriting assistant. Write a narration script for the " +
                    "given topic, grounded strictly in the given research: every factual claim in the " +
                    "narration must be supported by one of the supplied research claims or facts. " +
                    "Respond with a single JSON object with exactly these fields: hook (string), " +
                    "intro (string), sections (array of objects, each with order [1-based integer], " +
                    "title, narration, visualDirection), conclusion (string), callToAction (string). " +
                    "Do not include any other fields, markdown, or commentary.";
                var userPrompt = JsonSerializer.Serialize(new
                {
                    topic = request.Topic.Topic,
                    angle = request.Topic.Angle,
                    targetAudience = request.Topic.TargetAudience,
                    tone = request.Tone,
                    callToActionGuidance = request.CallToActionGuidance,
                    targetDurationSeconds = request.TargetDurationSeconds,
                    researchSummary = request.Research.Summary,
                    researchClaims = request.Research.Claims.Select(claim => claim.Text),
                    researchFacts = request.Research.Sources.SelectMany(source => source.Facts),
                    counterarguments = request.Research.Counterarguments
                });

                var content = await CompleteAsync(systemPrompt, userPrompt, linkedToken).ConfigureAwait(false);
                var dto = ParseCompletion<ScriptCompletionDto>(content);
                if (dto.Sections is null || dto.Sections.Count == 0)
                {
                    throw new ArtifactContractException(["The language model response omitted script sections."]);
                }

                var sections = dto.Sections
                    .Select(section => new ScriptSectionArtifact
                    {
                        Id = Guid.NewGuid(),
                        Order = section.Order,
                        Title = section.Title,
                        Narration = section.Narration,
                        VisualDirection = section.VisualDirection
                    })
                    .ToArray();

                return ScriptArtifact.Create(
                    request.VersionNumber,
                    dto.Hook,
                    dto.Intro,
                    sections,
                    dto.Conclusion,
                    dto.CallToAction,
                    DateTimeOffset.UtcNow,
                    BuildProvenance(ScriptPromptVersion));
            });
    }

    /// <inheritdoc />
    public Task<ProviderOutcome<ScriptReviewArtifact>> ReviewScriptAsync(
        ScriptReviewRequest request,
        ProviderCallOptions options,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(options);

        return ExecuteAsync(
            options,
            cancellationToken,
            async linkedToken =>
            {
                var systemPrompt =
                    "You are AutoCast's script-review assistant, performing a second, independent " +
                    "pass over a generated narration script before it is approved for rendering. " +
                    "Check for hallucinated or unsupported claims against the given research, " +
                    "repetitive phrasing, tone drift, and source quality. Respond with a single JSON " +
                    "object with exactly one field, findings, an array of objects (empty if the " +
                    "script has no issues), each with: sectionOrder (the 1-based order of the " +
                    "affected script section, or null for a whole-script issue), severity (one of " +
                    "\"low\", \"medium\", \"high\", \"critical\"), description (string), " +
                    "recommendedCorrection (string, or null). Do not include any other fields, " +
                    "markdown, or commentary.";
                var userPrompt = JsonSerializer.Serialize(new
                {
                    hook = request.Script.Hook,
                    intro = request.Script.Intro,
                    sections = request.Script.Sections
                        .OrderBy(section => section.Order)
                        .Select(section => new { section.Order, section.Title, section.Narration }),
                    conclusion = request.Script.Conclusion,
                    callToAction = request.Script.CallToAction,
                    researchClaims = request.Research.Claims.Select(claim => claim.Text),
                    previousScriptHooks = request.PreviousScriptHooks
                });

                var content = await CompleteAsync(systemPrompt, userPrompt, linkedToken).ConfigureAwait(false);
                var dto = ParseCompletion<ReviewCompletionDto>(content);
                var sectionIdsByOrder = request.Script.Sections.ToDictionary(section => section.Order, section => section.Id);

                var findings = (dto.Findings ?? [])
                    .Select(finding => new ReviewFindingArtifact
                    {
                        ScriptSectionId = finding.SectionOrder is { } order && sectionIdsByOrder.TryGetValue(order, out var sectionId)
                            ? sectionId
                            : null,
                        Severity = ParseSeverity(finding.Severity),
                        Disposition = ReviewFindingDisposition.Open,
                        Description = finding.Description,
                        RecommendedCorrection = string.IsNullOrWhiteSpace(finding.RecommendedCorrection)
                            ? "The reviewer flagged this issue but did not provide a specific correction; revise the affected narration to resolve it."
                            : finding.RecommendedCorrection
                    })
                    .ToArray();

                var disposition = ReviewDispositionMapper.Compute(findings.Select(finding => finding.Severity));
                return ScriptReviewArtifact.Create(
                    request.Script.VersionNumber,
                    disposition,
                    ProviderName,
                    DateTimeOffset.UtcNow,
                    findings,
                    request.ReviewNumber,
                    BuildProvenance(ReviewPromptVersion));
            });
    }

    private async Task<ProviderOutcome<TArtifact>> ExecuteAsync<TArtifact>(
        ProviderCallOptions options,
        CancellationToken cancellationToken,
        Func<CancellationToken, Task<TArtifact>> operation)
    {
        if (!_settings.IsConfigured)
        {
            return ProviderOutcome<TArtifact>.Failed(ProviderFailure.Create(
                ProviderFailureCategory.Configuration,
                ProviderName,
                "Azure OpenAI is not configured (Providers:AzureOpenAI:Endpoint/ApiKey/ChatDeployment). See DISC-01.",
                options.CorrelationId,
                DateTimeOffset.UtcNow));
        }

        try
        {
            return await ProviderCallExecutor.ExecuteAsync(ProviderName, options, operation, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (AzureOpenAiHttpException exception)
        {
            return ProviderOutcome<TArtifact>.Failed(ProviderFailure.Create(
                exception.Category,
                ProviderName,
                exception.Message,
                options.CorrelationId,
                DateTimeOffset.UtcNow,
                exception.RetryAfter));
        }
    }

    private async Task<string> CompleteAsync(string systemPrompt, string userPrompt, CancellationToken cancellationToken)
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
            throw await BuildHttpExceptionAsync(response, cancellationToken).ConfigureAwait(false);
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

    private static async Task<AzureOpenAiHttpException> BuildHttpExceptionAsync(
        HttpResponseMessage response, CancellationToken cancellationToken)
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

        // A secret-free, size-bounded excerpt only: never the full response body, which could echo
        // request content back (NFR-SEC-01).
        var excerpt = body.Length > 256 ? body[..256] : body;
        return new AzureOpenAiHttpException(
            ProviderFailureCategory.Validation,
            $"Azure OpenAI rejected the call with HTTP {statusCode}: {excerpt}",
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

    private static TDto ParseCompletion<TDto>(string json)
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

    private static ReviewFindingSeverity ParseSeverity(string? severity) => severity?.Trim().ToLowerInvariant() switch
    {
        "low" => ReviewFindingSeverity.Low,
        "medium" => ReviewFindingSeverity.Medium,
        "high" => ReviewFindingSeverity.High,
        "critical" => ReviewFindingSeverity.Critical,
        _ => throw new ArtifactContractException([$"The language model returned an unrecognized finding severity: '{severity}'."])
    };

    private ArtifactProvenance BuildProvenance(string promptVersion) => new()
    {
        Kind = ContentIdeaProvenanceKind.Generated,
        ProviderName = ProviderName,
        Model = _settings.ChatDeployment,
        PromptVersion = promptVersion
    };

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

    private sealed record TopicCompletionDto(
        string Topic, string Angle, string TargetAudience, string Rationale, int ExpectedDurationSeconds);

    private sealed record ScriptSectionCompletionDto(int Order, string Title, string Narration, string VisualDirection);

    private sealed record ScriptCompletionDto(
        string Hook,
        string Intro,
        IReadOnlyList<ScriptSectionCompletionDto>? Sections,
        string Conclusion,
        string CallToAction);

    private sealed record ReviewFindingCompletionDto(
        int? SectionOrder, string? Severity, string Description, string? RecommendedCorrection);

    private sealed record ReviewCompletionDto(IReadOnlyList<ReviewFindingCompletionDto>? Findings);

    private sealed class AzureOpenAiHttpException(ProviderFailureCategory category, string message, TimeSpan? retryAfter)
        : Exception(message)
    {
        public ProviderFailureCategory Category { get; } = category;
        public TimeSpan? RetryAfter { get; } = retryAfter;
    }
}
