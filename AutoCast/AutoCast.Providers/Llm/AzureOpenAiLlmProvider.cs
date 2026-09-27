using System.Text.Json;
using AutoCast.Domain.Artifacts;
using AutoCast.Domain.Enums;
using AutoCast.Providers.Common;

namespace AutoCast.Providers.Llm;

/// <summary>
/// <see cref="ILLMProvider"/> adapter for Azure OpenAI chat completions with JSON-mode structured
/// output (DISC-01). Every call is bounded by <see cref="ProviderCallExecutor"/> (via the shared
/// <see cref="AzureOpenAiChatCompletionClient"/>), resolves its own configuration from an injected
/// <see cref="AzureOpenAiProviderSettings"/> rather than a global static, and fails closed with a
/// <see cref="ProviderFailureCategory.Configuration"/> outcome when required settings are missing -
/// it never fabricates a success.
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

    /// <summary>The prompt version recorded on generated publication metadata.</summary>
    public const string MetadataPromptVersion = "metadata-v1";

    private readonly AzureOpenAiChatCompletionClient _client;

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
        _client = new AzureOpenAiChatCompletionClient(httpClient, settings);
    }

    /// <inheritdoc />
    public Task<ProviderOutcome<TopicArtifact>> GenerateTopicAsync(
        TopicGenerationRequest request,
        ProviderCallOptions options,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(options);

        return _client.ExecuteAsync(
            ProviderName,
            options,
            async linkedToken =>
            {
                const string systemPrompt =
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

                var content = await _client.CompleteAsync(systemPrompt, userPrompt, linkedToken).ConfigureAwait(false);
                var dto = AzureOpenAiChatCompletionClient.ParseCompletion<TopicCompletionDto>(content);
                return TopicArtifact.Create(
                    dto.Topic,
                    dto.Angle,
                    dto.TargetAudience,
                    dto.Rationale,
                    dto.ExpectedDurationSeconds,
                    DateTimeOffset.UtcNow,
                    BuildProvenance(TopicPromptVersion),
                    artifactVersion: 1);
            },
            cancellationToken);
    }

    /// <inheritdoc />
    public Task<ProviderOutcome<ScriptArtifact>> GenerateScriptAsync(
        ScriptGenerationRequest request,
        ProviderCallOptions options,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(options);

        return _client.ExecuteAsync(
            ProviderName,
            options,
            async linkedToken =>
            {
                const string systemPrompt =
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

                var content = await _client.CompleteAsync(systemPrompt, userPrompt, linkedToken).ConfigureAwait(false);
                var dto = AzureOpenAiChatCompletionClient.ParseCompletion<ScriptCompletionDto>(content);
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
            },
            cancellationToken);
    }

    /// <inheritdoc />
    public Task<ProviderOutcome<ScriptReviewArtifact>> ReviewScriptAsync(
        ScriptReviewRequest request,
        ProviderCallOptions options,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(options);

        return _client.ExecuteAsync(
            ProviderName,
            options,
            async linkedToken =>
            {
                const string systemPrompt =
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

                var content = await _client.CompleteAsync(systemPrompt, userPrompt, linkedToken).ConfigureAwait(false);
                var dto = AzureOpenAiChatCompletionClient.ParseCompletion<ReviewCompletionDto>(content);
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
            },
            cancellationToken);
    }

    /// <inheritdoc />
    public Task<ProviderOutcome<PublicationMetadataArtifact>> GenerateMetadataAsync(
        MetadataGenerationRequest request,
        ProviderCallOptions options,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(options);

        return _client.ExecuteAsync(
            ProviderName,
            options,
            async linkedToken =>
            {
                const string systemPrompt =
                    "You are AutoCast's publication-metadata assistant. Given a ready narration " +
                    "script, produce YouTube publication metadata. Respond with a single JSON object " +
                    "with exactly these fields: titleCandidates (array of objects, each with title " +
                    "[string, max 100 chars] and style [string describing the title's angle, e.g. " +
                    "\"curiosity\", \"how-to\", \"number-list\"]; at least 2 candidates), " +
                    "description (string, max 5000 chars), tags (array of strings), hashtags (array " +
                    "of strings), playlistRecommendation (string or null), pinnedCommentDraft (string " +
                    "or null), shortDescription (string, max 1000 chars), socialPromotionText (string " +
                    "or null), thumbnailPrompt (string describing a suggested thumbnail composition). " +
                    "Never include a chapters field. Do not include any other fields, markdown, or commentary.";
                var userPrompt = JsonSerializer.Serialize(new
                {
                    topic = request.Topic.Topic,
                    angle = request.Topic.Angle,
                    hook = request.Script.Hook,
                    intro = request.Script.Intro,
                    sections = request.Script.Sections
                        .OrderBy(section => section.Order)
                        .Select(section => new { section.Order, section.Title, section.Narration }),
                    conclusion = request.Script.Conclusion,
                    callToAction = request.Script.CallToAction,
                    tone = request.Tone,
                    callToActionGuidance = request.CallToActionGuidance,
                    titleCandidateCount = request.TitleCandidateCount
                });

                var content = await _client.CompleteAsync(systemPrompt, userPrompt, linkedToken).ConfigureAwait(false);
                var dto = AzureOpenAiChatCompletionClient.ParseCompletion<MetadataCompletionDto>(content);
                if (dto.TitleCandidates is null || dto.TitleCandidates.Count == 0)
                {
                    throw new ArtifactContractException(["The language model response omitted title candidates."]);
                }

                var titleCandidates = dto.TitleCandidates
                    .Select(candidate => new TitleCandidateArtifact
                    {
                        Id = Guid.NewGuid(),
                        Title = candidate.Title,
                        Style = candidate.Style
                    })
                    .ToArray();

                return new PublicationMetadataArtifact
                {
                    SchemaVersion = 1,
                    VersionNumber = request.VersionNumber,
                    TitleCandidates = titleCandidates,
                    SelectedTitleCandidateId = titleCandidates[0].Id,
                    Description = dto.Description,
                    Tags = dto.Tags ?? [],
                    Hashtags = dto.Hashtags ?? [],
                    ThumbnailPrompt = dto.ThumbnailPrompt,
                    PlaylistRecommendation = dto.PlaylistRecommendation,
                    PinnedCommentDraft = dto.PinnedCommentDraft,
                    ShortDescription = dto.ShortDescription,
                    SocialPromotionText = dto.SocialPromotionText,
                    Chapters = [],
                    GeneratedAtUtc = DateTimeOffset.UtcNow
                };
            },
            cancellationToken);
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
        Model = _client.ChatDeployment,
        PromptVersion = promptVersion
    };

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

    private sealed record TitleCandidateCompletionDto(string Title, string Style);

    private sealed record MetadataCompletionDto(
        IReadOnlyList<TitleCandidateCompletionDto>? TitleCandidates,
        string Description,
        IReadOnlyList<string>? Tags,
        IReadOnlyList<string>? Hashtags,
        string? PlaylistRecommendation,
        string? PinnedCommentDraft,
        string ShortDescription,
        string? SocialPromotionText,
        string ThumbnailPrompt);
}
