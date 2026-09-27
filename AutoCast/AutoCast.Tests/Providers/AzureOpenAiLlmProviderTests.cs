using System.Net;
using System.Text;
using System.Text.Json;
using AutoCast.Domain.Artifacts;
using AutoCast.Domain.Enums;
using AutoCast.Providers.Common;
using AutoCast.Providers.Llm;
using AutoCast.Tests.Support.Fakes;

namespace AutoCast.Tests.Providers;

/// <summary>
/// Contract tests for <see cref="AzureOpenAiLlmProvider"/> using a fake <see cref="HttpMessageHandler"/>
/// with canned JSON responses (DISC-01) - no live credentials or network access.
/// </summary>
public sealed class AzureOpenAiLlmProviderTests
{
    private static readonly ProviderCallOptions Options = ProviderCallOptions.Create(TimeSpan.FromSeconds(5));

    [Fact]
    public async Task GenerateTopicAsync_WhenNotConfigured_FailsClosedWithoutCallingHttp()
    {
        var handler = new FakeHttpMessageHandler(_ => throw new InvalidOperationException("Should not be called."));
        var provider = CreateProvider(handler, new AzureOpenAiProviderSettings(null, null, null));

        var outcome = await provider.GenerateTopicAsync(TopicRequest(), Options, CancellationToken.None);

        Assert.False(outcome.IsSuccess);
        Assert.Equal(ProviderFailureCategory.Configuration, outcome.Failure!.Category);
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task GenerateTopicAsync_WhenModelReturnsValidJson_ProducesTopicArtifactWithProvenance()
    {
        var handler = new FakeHttpMessageHandler(_ => JsonResponse(HttpStatusCode.OK, ChatEnvelope(new
        {
            topic = "How rainbows form",
            angle = "Explain refraction with a single droplet.",
            targetAudience = "Curious general audiences",
            rationale = "Familiar, easy to visualize.",
            expectedDurationSeconds = 600
        })));
        var provider = CreateProvider(handler, ValidSettings());

        var outcome = await provider.GenerateTopicAsync(TopicRequest(), Options, CancellationToken.None);

        Assert.True(outcome.IsSuccess);
        var artifact = outcome.Value!;
        Assert.Equal("How rainbows form", artifact.Topic);
        Assert.Equal(600, artifact.ExpectedDurationSeconds);
        Assert.Equal(ContentIdeaProvenanceKind.Generated, artifact.Provenance.Kind);
        Assert.Equal(AzureOpenAiLlmProvider.ProviderName, artifact.Provenance.ProviderName);
        Assert.Equal("gpt-4o-fake", artifact.Provenance.Model);
        Assert.Equal(AzureOpenAiLlmProvider.TopicPromptVersion, artifact.Provenance.PromptVersion);
    }

    [Fact]
    public async Task GenerateTopicAsync_WhenModelReturnsMalformedJson_FailsWithValidationCategory()
    {
        var handler = new FakeHttpMessageHandler(_ => JsonResponse(HttpStatusCode.OK, ChatEnvelopeRaw("not json at all")));
        var provider = CreateProvider(handler, ValidSettings());

        var outcome = await provider.GenerateTopicAsync(TopicRequest(), Options, CancellationToken.None);

        Assert.False(outcome.IsSuccess);
        Assert.Equal(ProviderFailureCategory.Validation, outcome.Failure!.Category);
    }

    [Fact]
    public async Task GenerateTopicAsync_WhenModelOmitsRequiredField_FailsWithValidationCategory()
    {
        var handler = new FakeHttpMessageHandler(_ => JsonResponse(HttpStatusCode.OK, ChatEnvelope(new
        {
            topic = "",
            angle = "An angle.",
            targetAudience = "Everyone",
            rationale = "Reasons.",
            expectedDurationSeconds = 600
        })));
        var provider = CreateProvider(handler, ValidSettings());

        var outcome = await provider.GenerateTopicAsync(TopicRequest(), Options, CancellationToken.None);

        Assert.False(outcome.IsSuccess);
        Assert.Equal(ProviderFailureCategory.Validation, outcome.Failure!.Category);
    }

    [Fact]
    public async Task GenerateTopicAsync_WhenHttpReturnsTooManyRequests_FailsWithRateLimitedCategory()
    {
        var handler = new FakeHttpMessageHandler(_ =>
        {
            var response = new HttpResponseMessage(HttpStatusCode.TooManyRequests);
            response.Headers.Add("Retry-After", "5");
            return response;
        });
        var provider = CreateProvider(handler, ValidSettings());

        var outcome = await provider.GenerateTopicAsync(TopicRequest(), Options, CancellationToken.None);

        Assert.False(outcome.IsSuccess);
        Assert.Equal(ProviderFailureCategory.RateLimited, outcome.Failure!.Category);
        Assert.True(outcome.Failure.IsRetryable);
    }

    [Fact]
    public async Task GenerateTopicAsync_WhenHttpReturnsServerError_FailsWithTransientCategory()
    {
        var handler = new FakeHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.InternalServerError));
        var provider = CreateProvider(handler, ValidSettings());

        var outcome = await provider.GenerateTopicAsync(TopicRequest(), Options, CancellationToken.None);

        Assert.False(outcome.IsSuccess);
        Assert.Equal(ProviderFailureCategory.Transient, outcome.Failure!.Category);
    }

    [Fact]
    public async Task GenerateTopicAsync_WhenHttpReturnsUnauthorized_FailsWithPermanentCategory()
    {
        var handler = new FakeHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.Unauthorized));
        var provider = CreateProvider(handler, ValidSettings());

        var outcome = await provider.GenerateTopicAsync(TopicRequest(), Options, CancellationToken.None);

        Assert.False(outcome.IsSuccess);
        Assert.Equal(ProviderFailureCategory.Permanent, outcome.Failure!.Category);
        Assert.False(outcome.Failure.IsRetryable);
    }

    [Fact]
    public async Task GenerateScriptAsync_WhenModelReturnsValidJson_ProducesScriptArtifact()
    {
        var handler = new FakeHttpMessageHandler(_ => JsonResponse(HttpStatusCode.OK, ChatEnvelope(new
        {
            hook = "A rainbow is not an object.",
            intro = "Follow one beam of light.",
            sections = new object[]
            {
                new { order = 1, title = "Entering the droplet", narration = "Light bends.", visualDirection = "Show refraction." },
                new { order = 2, title = "Separating colors", narration = "Colors spread.", visualDirection = "Show dispersion." }
            },
            conclusion = "That's how rainbows form.",
            callToAction = "Subscribe for more."
        })));
        var provider = CreateProvider(handler, ValidSettings());

        var outcome = await provider.GenerateScriptAsync(ScriptRequest(), Options, CancellationToken.None);

        Assert.True(outcome.IsSuccess);
        var script = outcome.Value!;
        Assert.Equal(2, script.Sections.Count);
        Assert.Equal([1, 2], script.Sections.Select(section => section.Order).OrderBy(order => order));
        Assert.Equal(AzureOpenAiLlmProvider.ScriptPromptVersion, script.Provenance!.PromptVersion);
    }

    [Fact]
    public async Task ReviewScriptAsync_MapsFindingsToSectionsAndComputesDisposition()
    {
        var script = ScriptArtifactWithTwoSections();
        var handler = new FakeHttpMessageHandler(_ => JsonResponse(HttpStatusCode.OK, ChatEnvelope(new
        {
            findings = new object[]
            {
                new
                {
                    sectionOrder = 1,
                    severity = "high",
                    description = "Unsupported claim.",
                    recommendedCorrection = "Cite the source fact."
                }
            }
        })));
        var provider = CreateProvider(handler, ValidSettings());

        var outcome = await provider.ReviewScriptAsync(
            new ScriptReviewRequest
            {
                Script = script,
                Research = BuildResearchArtifact(),
                PreviousScriptHooks = []
            },
            Options,
            CancellationToken.None);

        Assert.True(outcome.IsSuccess);
        var review = outcome.Value!;
        Assert.Equal(ReviewDisposition.NeedsRevision, review.Disposition);
        var finding = Assert.Single(review.Findings);
        Assert.Equal(script.Sections[0].Id, finding.ScriptSectionId);
        Assert.Equal(ReviewFindingSeverity.High, finding.Severity);
    }

    [Fact]
    public async Task ReviewScriptAsync_WhenNoFindings_ProducesPassDisposition()
    {
        var script = ScriptArtifactWithTwoSections();
        var handler = new FakeHttpMessageHandler(_ => JsonResponse(HttpStatusCode.OK, ChatEnvelope(new { findings = Array.Empty<object>() })));
        var provider = CreateProvider(handler, ValidSettings());

        var outcome = await provider.ReviewScriptAsync(
            new ScriptReviewRequest
            {
                Script = script,
                Research = BuildResearchArtifact(),
                PreviousScriptHooks = []
            },
            Options,
            CancellationToken.None);

        Assert.True(outcome.IsSuccess);
        Assert.Equal(ReviewDisposition.Pass, outcome.Value!.Disposition);
    }

    [Fact]
    public async Task GenerateMetadataAsync_WhenModelReturnsValidJson_ProducesArtifactWithSelectedTitle()
    {
        var handler = new FakeHttpMessageHandler(_ => JsonResponse(HttpStatusCode.OK, ChatEnvelope(new
        {
            titleCandidates = new object[]
            {
                new { title = "How Rainbows Really Form", style = "curiosity" },
                new { title = "The Physics Behind Rainbows", style = "educational" }
            },
            description = "A description of rainbows.",
            tags = new[] { "science", "rainbows" },
            hashtags = new[] { "#science" },
            playlistRecommendation = (string?)null,
            pinnedCommentDraft = (string?)null,
            shortDescription = "Rainbows explained.",
            socialPromotionText = (string?)null,
            thumbnailPrompt = "A vivid rainbow over a droplet."
        })));
        var provider = CreateProvider(handler, ValidSettings());

        var outcome = await provider.GenerateMetadataAsync(MetadataRequest(), Options, CancellationToken.None);

        Assert.True(outcome.IsSuccess);
        var artifact = outcome.Value!;
        Assert.Equal(2, artifact.TitleCandidates.Count);
        Assert.Equal(artifact.TitleCandidates[0].Id, artifact.SelectedTitleCandidateId);
        Assert.Empty(artifact.Chapters);
        Assert.Equal("A description of rainbows.", artifact.Description);
    }

    [Fact]
    public async Task GenerateMetadataAsync_WhenModelOmitsTitleCandidates_FailsWithValidationCategory()
    {
        var handler = new FakeHttpMessageHandler(_ => JsonResponse(HttpStatusCode.OK, ChatEnvelope(new
        {
            titleCandidates = Array.Empty<object>(),
            description = "A description.",
            tags = Array.Empty<string>(),
            hashtags = Array.Empty<string>(),
            shortDescription = "Short.",
            thumbnailPrompt = "Prompt."
        })));
        var provider = CreateProvider(handler, ValidSettings());

        var outcome = await provider.GenerateMetadataAsync(MetadataRequest(), Options, CancellationToken.None);

        Assert.False(outcome.IsSuccess);
        Assert.Equal(ProviderFailureCategory.Validation, outcome.Failure!.Category);
    }

    [Fact]
    public async Task GenerateMetadataAsync_WhenNotConfigured_FailsClosedWithoutCallingHttp()
    {
        var handler = new FakeHttpMessageHandler(_ => throw new InvalidOperationException("Should not be called."));
        var provider = CreateProvider(handler, new AzureOpenAiProviderSettings(null, null, null));

        var outcome = await provider.GenerateMetadataAsync(MetadataRequest(), Options, CancellationToken.None);

        Assert.False(outcome.IsSuccess);
        Assert.Equal(ProviderFailureCategory.Configuration, outcome.Failure!.Category);
        Assert.Empty(handler.Requests);
    }

    private static MetadataGenerationRequest MetadataRequest() => new()
    {
        Topic = BuildTopicArtifact(),
        Script = ScriptArtifactWithTwoSections(),
        Tone = "Friendly",
        CallToActionGuidance = "Ask viewers to subscribe.",
        TitleCandidateCount = 2,
        VersionNumber = 1
    };

    private static AzureOpenAiLlmProvider CreateProvider(HttpMessageHandler handler, AzureOpenAiProviderSettings settings)
    {
        var httpClient = new HttpClient(handler) { BaseAddress = new Uri("https://fake.openai.azure.com") };
        return new AzureOpenAiLlmProvider(httpClient, settings);
    }

    private static AzureOpenAiProviderSettings ValidSettings() =>
        new("https://fake.openai.azure.com", "fake-api-key", "gpt-4o-fake");

    private static TopicGenerationRequest TopicRequest() => new()
    {
        ChannelTopic = "Everyday science",
        Audience = "Curious general audiences",
        Tone = "Friendly",
        AllowedTopics = ["Physics"],
        ExcludedTopics = [],
        EditorialConstraints = [],
        RecentTopics = [],
        TargetDurationSeconds = 600
    };

    private static ScriptGenerationRequest ScriptRequest() => new()
    {
        Topic = BuildTopicArtifact(),
        Research = BuildResearchArtifact(),
        Tone = "Friendly",
        CallToActionGuidance = "Ask viewers to subscribe.",
        TargetDurationSeconds = 600,
        VersionNumber = 1
    };

    private static TopicArtifact BuildTopicArtifact() => TopicArtifact.Create(
        "How rainbows form",
        "Explain refraction with a single droplet.",
        "Curious general audiences",
        "Familiar, easy to visualize.",
        600,
        DateTimeOffset.UtcNow,
        new ArtifactProvenance { Kind = ContentIdeaProvenanceKind.Manual, Source = "test" });

    private static ResearchArtifact BuildResearchArtifact()
    {
        var sourceId = Guid.NewGuid();
        return ResearchArtifact.Create(
            versionNumber: 1,
            summary: "Refraction and dispersion explain rainbows.",
            generatedAtUtc: DateTimeOffset.UtcNow,
            sources:
            [
                new ResearchSourceArtifact
                {
                    Id = sourceId,
                    Url = "https://example.test/source",
                    Title = "Light and Rainbows",
                    Publisher = "Example",
                    RetrievedAtUtc = DateTimeOffset.UtcNow,
                    Facts = ["Refraction bends light at a boundary."]
                }
            ],
            claims:
            [
                new ResearchClaimArtifact { Id = Guid.NewGuid(), Text = "Refraction bends light.", SourceIds = [sourceId] }
            ]);
    }

    private static ScriptArtifact ScriptArtifactWithTwoSections() => ScriptArtifact.Create(
        versionNumber: 1,
        hook: "A rainbow is not an object.",
        intro: "Follow one beam of light.",
        sections:
        [
            new ScriptSectionArtifact { Id = Guid.NewGuid(), Order = 1, Title = "Entering the droplet", Narration = "Light bends.", VisualDirection = "Show refraction." },
            new ScriptSectionArtifact { Id = Guid.NewGuid(), Order = 2, Title = "Separating colors", Narration = "Colors spread.", VisualDirection = "Show dispersion." }
        ],
        conclusion: "That's how rainbows form.",
        callToAction: "Subscribe for more.",
        generatedAtUtc: DateTimeOffset.UtcNow);

    private static object ChatEnvelope(object innerContent) => ChatEnvelopeRaw(JsonSerializer.Serialize(innerContent));

    private static object ChatEnvelopeRaw(string content) => new
    {
        choices = new object[]
        {
            new { message = new { content } }
        }
    };

    private static HttpResponseMessage JsonResponse(HttpStatusCode statusCode, object body)
    {
        var json = JsonSerializer.Serialize(body);
        return new HttpResponseMessage(statusCode)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json")
        };
    }
}
