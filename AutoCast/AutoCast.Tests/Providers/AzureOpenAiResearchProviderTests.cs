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
/// Contract tests for <see cref="AzureOpenAiResearchProvider"/> using a fake
/// <see cref="HttpMessageHandler"/> with canned JSON responses (DISC-01) - no live credentials or
/// network access. Covers TASK-CONTENT-08's "source tracing" and "quality findings" expectations:
/// every claim must resolve to a real source produced in the same response.
/// </summary>
public sealed class AzureOpenAiResearchProviderTests
{
    private static readonly ProviderCallOptions Options = ProviderCallOptions.Create(TimeSpan.FromSeconds(5));

    [Fact]
    public async Task ResearchTopicAsync_WhenNotConfigured_FailsClosedWithoutCallingHttp()
    {
        var handler = new FakeHttpMessageHandler(_ => throw new InvalidOperationException("Should not be called."));
        var provider = CreateProvider(handler, new AzureOpenAiProviderSettings(null, null, null));

        var outcome = await provider.ResearchTopicAsync(Request(), Options, CancellationToken.None);

        Assert.False(outcome.IsSuccess);
        Assert.Equal(ProviderFailureCategory.Configuration, outcome.Failure!.Category);
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task ResearchTopicAsync_WhenModelReturnsValidJson_ProducesResearchArtifactWithSourceTracingAndProvenance()
    {
        var handler = new FakeHttpMessageHandler(_ => JsonResponse(HttpStatusCode.OK, ChatEnvelope(new
        {
            summary = "Water droplets disperse sunlight into visible colors.",
            sources = new object[]
            {
                new
                {
                    url = "https://example.test/rainbows",
                    title = "Light and Rainbows",
                    publisher = "Example Institute",
                    author = (string?)null,
                    retrievedAtUtc = "2026-09-25T12:00:00Z",
                    facts = new[] { "Refraction bends light at a boundary." },
                    statistics = Array.Empty<string>(),
                    quotes = Array.Empty<string>()
                }
            },
            claims = new object[]
            {
                new { text = "Refraction separates white light into colors.", sourceIndexes = new[] { 1 } }
            },
            counterarguments = new[] { "A rainbow's position depends on the viewer." }
        })));
        var provider = CreateProvider(handler, ValidSettings());

        var outcome = await provider.ResearchTopicAsync(Request(), Options, CancellationToken.None);

        Assert.True(outcome.IsSuccess);
        var artifact = outcome.Value!;
        var source = Assert.Single(artifact.Sources);
        var claim = Assert.Single(artifact.Claims);
        Assert.Contains(source.Id, claim.SourceIds);
        Assert.Single(artifact.Counterarguments);
        Assert.Equal(ContentIdeaProvenanceKind.Generated, artifact.Provenance!.Kind);
        Assert.Equal(AzureOpenAiResearchProvider.ProviderName, artifact.Provenance.ProviderName);
        Assert.Equal(AzureOpenAiResearchProvider.ResearchPromptVersion, artifact.Provenance.PromptVersion);
    }

    [Fact]
    public async Task ResearchTopicAsync_WhenClaimCitesOutOfRangeSourceIndex_FailsWithValidationCategory()
    {
        var handler = new FakeHttpMessageHandler(_ => JsonResponse(HttpStatusCode.OK, ChatEnvelope(new
        {
            summary = "Summary.",
            sources = new object[]
            {
                new
                {
                    url = "https://example.test/a",
                    title = "Title",
                    publisher = "Publisher",
                    author = (string?)null,
                    retrievedAtUtc = "2026-09-25T12:00:00Z",
                    facts = new[] { "A fact." },
                    statistics = Array.Empty<string>(),
                    quotes = Array.Empty<string>()
                }
            },
            claims = new object[]
            {
                new { text = "An unsupported claim.", sourceIndexes = new[] { 5 } }
            },
            counterarguments = Array.Empty<string>()
        })));
        var provider = CreateProvider(handler, ValidSettings());

        var outcome = await provider.ResearchTopicAsync(Request(), Options, CancellationToken.None);

        Assert.False(outcome.IsSuccess);
        Assert.Equal(ProviderFailureCategory.Validation, outcome.Failure!.Category);
    }

    [Fact]
    public async Task ResearchTopicAsync_WhenClaimHasNoCitation_FailsWithValidationCategory()
    {
        var handler = new FakeHttpMessageHandler(_ => JsonResponse(HttpStatusCode.OK, ChatEnvelope(new
        {
            summary = "Summary.",
            sources = new object[]
            {
                new
                {
                    url = "https://example.test/a",
                    title = "Title",
                    publisher = "Publisher",
                    author = (string?)null,
                    retrievedAtUtc = "2026-09-25T12:00:00Z",
                    facts = new[] { "A fact." },
                    statistics = Array.Empty<string>(),
                    quotes = Array.Empty<string>()
                }
            },
            claims = new object[]
            {
                new { text = "An uncited claim.", sourceIndexes = Array.Empty<int>() }
            },
            counterarguments = Array.Empty<string>()
        })));
        var provider = CreateProvider(handler, ValidSettings());

        var outcome = await provider.ResearchTopicAsync(Request(), Options, CancellationToken.None);

        Assert.False(outcome.IsSuccess);
        Assert.Equal(ProviderFailureCategory.Validation, outcome.Failure!.Category);
    }

    [Fact]
    public async Task ResearchTopicAsync_WhenModelOmitsSources_FailsWithValidationCategory()
    {
        var handler = new FakeHttpMessageHandler(_ => JsonResponse(HttpStatusCode.OK, ChatEnvelope(new
        {
            summary = "Summary.",
            sources = Array.Empty<object>(),
            claims = Array.Empty<object>(),
            counterarguments = Array.Empty<string>()
        })));
        var provider = CreateProvider(handler, ValidSettings());

        var outcome = await provider.ResearchTopicAsync(Request(), Options, CancellationToken.None);

        Assert.False(outcome.IsSuccess);
        Assert.Equal(ProviderFailureCategory.Validation, outcome.Failure!.Category);
    }

    [Fact]
    public async Task ResearchTopicAsync_WhenHttpReturnsTooManyRequests_FailsWithRateLimitedCategory()
    {
        var handler = new FakeHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.TooManyRequests));
        var provider = CreateProvider(handler, ValidSettings());

        var outcome = await provider.ResearchTopicAsync(Request(), Options, CancellationToken.None);

        Assert.False(outcome.IsSuccess);
        Assert.Equal(ProviderFailureCategory.RateLimited, outcome.Failure!.Category);
    }

    private static AzureOpenAiResearchProvider CreateProvider(HttpMessageHandler handler, AzureOpenAiProviderSettings settings)
    {
        var httpClient = new HttpClient(handler) { BaseAddress = new Uri("https://fake.openai.azure.com") };
        return new AzureOpenAiResearchProvider(httpClient, settings);
    }

    private static AzureOpenAiProviderSettings ValidSettings() =>
        new("https://fake.openai.azure.com", "fake-api-key", "gpt-4o-fake");

    private static ResearchRequest Request() => new()
    {
        Topic = TopicArtifact.Create(
            "How rainbows form",
            "Explain refraction with a single droplet.",
            "Curious general audiences",
            "Familiar, easy to visualize.",
            600,
            DateTimeOffset.UtcNow,
            new ArtifactProvenance { Kind = ContentIdeaProvenanceKind.Manual, Source = "test" }),
        TrustedSources = ["https://example.test"],
        VersionNumber = 1
    };

    private static object ChatEnvelope(object innerContent) => new
    {
        choices = new object[]
        {
            new { message = new { content = JsonSerializer.Serialize(innerContent) } }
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
