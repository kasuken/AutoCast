using System.Text.Json;
using AutoCast.Domain.Artifacts;
using AutoCast.Domain.Enums;
using AutoCast.Providers.Common;

namespace AutoCast.Providers.Llm;

/// <summary>
/// <see cref="IResearchProvider"/> adapter backed by the same Azure OpenAI chat-completions
/// deployment as <see cref="AzureOpenAiLlmProvider"/> (DISC-01: "Research - LLM-backed: the same
/// Azure OpenAI deployment, driven by a research-specific prompt that requires every claim to cite
/// at least one source"). Every claim the model proposes must reference one of the sources it also
/// proposed, in the same response; <see cref="ResearchArtifact.Validate"/> then structurally
/// enforces that requirement (FR-RESEARCH-02) - a claim citing no source, or a source reused past
/// what the model itself supplied, fails as an <see cref="ArtifactContractException"/>, which
/// <see cref="ProviderCallExecutor"/> already translates into a
/// <see cref="ProviderFailureCategory.Validation"/> outcome.
/// </summary>
public sealed class AzureOpenAiResearchProvider : IResearchProvider
{
    /// <summary>The provider name recorded on every outcome and failure produced by this adapter.</summary>
    public const string ProviderName = "AzureOpenAI";

    /// <summary>The prompt version recorded on generated research documents.</summary>
    public const string ResearchPromptVersion = "research-v1";

    private readonly AzureOpenAiChatCompletionClient _client;

    /// <summary>
    /// Creates an <see cref="AzureOpenAiResearchProvider"/>.
    /// </summary>
    /// <param name="httpClient">
    /// The HTTP client used to call the Azure OpenAI REST API. Contract tests inject one built on a
    /// fake <see cref="HttpMessageHandler"/> returning canned JSON, per DISC-01.
    /// </param>
    /// <param name="settings">The resolved, non-secret-logging Azure OpenAI configuration.</param>
    public AzureOpenAiResearchProvider(HttpClient httpClient, AzureOpenAiProviderSettings settings)
    {
        _client = new AzureOpenAiChatCompletionClient(httpClient, settings);
    }

    /// <inheritdoc />
    public Task<ProviderOutcome<ResearchArtifact>> ResearchTopicAsync(
        ResearchRequest request,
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
                    "You are AutoCast's research assistant. Research the given topic and produce " +
                    "supporting sources and claims for a narration script. Every claim you propose " +
                    "MUST cite at least one source from the sources array you also propose in this " +
                    "same response, by that source's 1-based index; never invent a claim with no " +
                    "citation. Prefer the given trusted sources when relevant. Respond with a single " +
                    "JSON object with exactly these fields: summary (string), sources (array of " +
                    "objects, each with url, title, publisher, retrievedAtUtc [ISO-8601 UTC string], " +
                    "facts [array of strings, at least one per source]), claims (array of objects, " +
                    "each with text [string] and sourceIndexes [array of 1-based integers indexing " +
                    "into sources, at least one per claim]), counterarguments (array of strings). Do " +
                    "not include any other fields, markdown, or commentary.";
                var userPrompt = JsonSerializer.Serialize(new
                {
                    topic = request.Topic.Topic,
                    angle = request.Topic.Angle,
                    rationale = request.Topic.Rationale,
                    targetAudience = request.Topic.TargetAudience,
                    trustedSources = request.TrustedSources
                });

                var content = await _client.CompleteAsync(systemPrompt, userPrompt, linkedToken).ConfigureAwait(false);
                var dto = AzureOpenAiChatCompletionClient.ParseCompletion<ResearchCompletionDto>(content);
                if (dto.Sources is null || dto.Sources.Count == 0)
                {
                    throw new ArtifactContractException(["The language model response omitted research sources."]);
                }

                if (dto.Claims is null || dto.Claims.Count == 0)
                {
                    throw new ArtifactContractException(["The language model response omitted research claims."]);
                }

                var sources = dto.Sources
                    .Select(source => (Id: Guid.NewGuid(), Dto: source))
                    .ToArray();

                var sourceArtifacts = sources
                    .Select(entry => new ResearchSourceArtifact
                    {
                        Id = entry.Id,
                        Url = entry.Dto.Url,
                        Title = entry.Dto.Title,
                        Publisher = entry.Dto.Publisher,
                        Author = entry.Dto.Author,
                        RetrievedAtUtc = ParseRetrievedAt(entry.Dto.RetrievedAtUtc),
                        Facts = entry.Dto.Facts ?? [],
                        Statistics = entry.Dto.Statistics ?? [],
                        Quotes = entry.Dto.Quotes ?? []
                    })
                    .ToArray();

                var claimArtifacts = dto.Claims
                    .Select(claim => new ResearchClaimArtifact
                    {
                        Id = Guid.NewGuid(),
                        Text = claim.Text,
                        SourceIds = ResolveSourceIds(claim.SourceIndexes, sources.Length, sources)
                    })
                    .ToArray();

                return ResearchArtifact.Create(
                    request.VersionNumber,
                    dto.Summary,
                    DateTimeOffset.UtcNow,
                    sourceArtifacts,
                    claimArtifacts,
                    dto.Counterarguments ?? [],
                    BuildProvenance());
            },
            cancellationToken);
    }

    private static IReadOnlyList<Guid> ResolveSourceIds(
        IReadOnlyList<int>? sourceIndexes, int sourceCount, (Guid Id, ResearchSourceCompletionDto Dto)[] sources)
    {
        if (sourceIndexes is null || sourceIndexes.Count == 0)
        {
            throw new ArtifactContractException(["The language model returned a claim with no cited source."]);
        }

        var ids = new List<Guid>(sourceIndexes.Count);
        foreach (var index in sourceIndexes)
        {
            if (index < 1 || index > sourceCount)
            {
                throw new ArtifactContractException(
                    [$"The language model returned a claim citing an out-of-range source index {index}."]);
            }

            ids.Add(sources[index - 1].Id);
        }

        return ids;
    }

    private static DateTimeOffset ParseRetrievedAt(string? retrievedAtUtc)
    {
        if (string.IsNullOrWhiteSpace(retrievedAtUtc) ||
            !DateTimeOffset.TryParse(
                retrievedAtUtc,
                System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.AssumeUniversal,
                out var parsed))
        {
            // Malformed/missing timestamp is treated as "retrieved now" rather than a hard failure,
            // since the retrieval moment is a bookkeeping detail the model is unreliable at
            // formatting exactly, not a factual claim requiring grounding.
            return DateTimeOffset.UtcNow;
        }

        return parsed.ToUniversalTime();
    }

    private ArtifactProvenance BuildProvenance() => new()
    {
        Kind = ContentIdeaProvenanceKind.Generated,
        ProviderName = ProviderName,
        Model = _client.ChatDeployment,
        PromptVersion = ResearchPromptVersion
    };

    private sealed record ResearchSourceCompletionDto(
        string Url,
        string Title,
        string Publisher,
        string? Author,
        string? RetrievedAtUtc,
        IReadOnlyList<string>? Facts,
        IReadOnlyList<string>? Statistics,
        IReadOnlyList<string>? Quotes);

    private sealed record ResearchClaimCompletionDto(string Text, IReadOnlyList<int>? SourceIndexes);

    private sealed record ResearchCompletionDto(
        string Summary,
        IReadOnlyList<ResearchSourceCompletionDto>? Sources,
        IReadOnlyList<ResearchClaimCompletionDto>? Claims,
        IReadOnlyList<string>? Counterarguments);
}
