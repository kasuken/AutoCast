using AutoCast.Domain.Artifacts;
using AutoCast.Domain.Enums;

namespace AutoCast.Tests.Domain;

/// <summary>
/// Covers TASK-CONTENT-08's provenance audit: <see cref="ResearchArtifact"/>,
/// <see cref="ScriptArtifact"/>, and <see cref="ScriptReviewArtifact"/> all carry an optional
/// <see cref="ArtifactProvenance"/> the same way <see cref="TopicArtifact"/> already did, it is
/// validated when present, and its absence (an older or manually-entered artifact) still
/// deserializes successfully from the existing, provenance-free fixtures.
/// </summary>
public sealed class ArtifactProvenanceTests
{
    [Fact]
    public void ResearchArtifact_WhenProvenanceOmitted_DeserializesFromTheExistingFixtureWithNullProvenance()
    {
        var artifact = ArtifactJsonSerializer.Deserialize<ResearchArtifact>(ReadFixture("research-v1.json"));
        Assert.Null(artifact.Provenance);
    }

    [Fact]
    public void ScriptArtifact_WhenProvenanceOmitted_DeserializesFromTheExistingFixtureWithNullProvenance()
    {
        var artifact = ArtifactJsonSerializer.Deserialize<ScriptArtifact>(ReadFixture("script-v1.json"));
        Assert.Null(artifact.Provenance);
    }

    [Fact]
    public void ScriptReviewArtifact_WhenProvenanceOmitted_DeserializesFromTheExistingFixtureWithNullProvenance()
    {
        var artifact = ArtifactJsonSerializer.Deserialize<ScriptReviewArtifact>(ReadFixture("script-review-v1.json"));
        Assert.Null(artifact.Provenance);
    }

    [Fact]
    public void ResearchArtifact_WhenProvenanceIsInvalid_FailsValidation()
    {
        var sourceId = Guid.NewGuid();
        var exception = Assert.Throws<ArtifactContractException>(() => ResearchArtifact.Create(
            1,
            "Summary",
            DateTimeOffset.UtcNow,
            [new ResearchSourceArtifact
            {
                Id = sourceId, Url = "https://example.test/a", Title = "T", Publisher = "P",
                RetrievedAtUtc = DateTimeOffset.UtcNow, Facts = ["A fact."]
            }],
            [new ResearchClaimArtifact { Id = Guid.NewGuid(), Text = "Claim", SourceIds = [sourceId] }],
            provenance: new ArtifactProvenance { Kind = ContentIdeaProvenanceKind.Generated }));

        Assert.Contains(exception.Errors, error => error.Contains("Provenance"));
    }

    [Fact]
    public void ScriptArtifact_WhenProvenanceIsValid_RoundTripsThroughSerialization()
    {
        var provenance = new ArtifactProvenance
        {
            Kind = ContentIdeaProvenanceKind.Generated,
            ProviderName = "AzureOpenAI",
            Model = "gpt-4o",
            PromptVersion = "script-v1"
        };
        var artifact = ScriptArtifact.Create(
            1, "Hook", "Intro",
            [new ScriptSectionArtifact { Id = Guid.NewGuid(), Order = 1, Title = "T", Narration = "N", VisualDirection = "V" }],
            "Conclusion", "CTA", DateTimeOffset.UtcNow, provenance);

        var json = ArtifactJsonSerializer.Serialize(artifact);
        var roundTripped = ArtifactJsonSerializer.Deserialize<ScriptArtifact>(json);

        Assert.NotNull(roundTripped.Provenance);
        Assert.Equal("AzureOpenAI", roundTripped.Provenance!.ProviderName);
        Assert.Equal("script-v1", roundTripped.Provenance.PromptVersion);
    }

    private static string ReadFixture(string fileName) =>
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Domain", "Fixtures", fileName));
}
