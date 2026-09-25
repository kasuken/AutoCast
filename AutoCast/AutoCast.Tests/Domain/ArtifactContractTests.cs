using System.Text.Json.Nodes;
using AutoCast.Domain.Artifacts;

namespace AutoCast.Tests.Domain;

public sealed class ArtifactContractTests
{
    [Theory]
    [InlineData("topic-v1.json")]
    [InlineData("research-v1.json")]
    [InlineData("script-v1.json")]
    [InlineData("script-review-v1.json")]
    [InlineData("publication-metadata-v1.json")]
    public void Versioned_fixtures_deserialize_validate_and_round_trip(string fixtureName)
    {
        var artifact = DeserializeFixture(fixtureName);

        artifact.Validate();
        var serialized = SerializeArtifact(artifact);
        var reserialized = SerializeArtifact(DeserializeArtifact(fixtureName, serialized));

        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(serialized), JsonNode.Parse(reserialized)));
    }

    [Fact]
    public void Deserialization_rejects_unsupported_schema_versions()
    {
        var artifact = JsonNode.Parse(ReadFixture("topic-v1.json"))!;
        artifact["schemaVersion"] = 2;

        var exception = Assert.Throws<ArtifactContractException>(
            () => ArtifactJsonSerializer.Deserialize<TopicArtifact>(artifact.ToJsonString()));

        Assert.Contains("schemaVersion must be 1.", exception.Errors);
    }

    [Fact]
    public void Deserialization_rejects_claims_that_reference_missing_research_sources()
    {
        var artifact = JsonNode.Parse(ReadFixture("research-v1.json"))!;
        artifact["claims"]![0]!["sourceIds"]![0] = Guid.NewGuid().ToString();

        var exception = Assert.Throws<ArtifactContractException>(
            () => ArtifactJsonSerializer.Deserialize<ResearchArtifact>(artifact.ToJsonString()));

        Assert.Contains(
            exception.Errors,
            error => error.Contains("reference one or more sources", StringComparison.Ordinal));
    }

    [Fact]
    public void Deserialization_rejects_nonconsecutive_script_sections()
    {
        var artifact = JsonNode.Parse(ReadFixture("script-v1.json"))!;
        artifact["sections"]![1]!["order"] = 3;

        var exception = Assert.Throws<ArtifactContractException>(
            () => ArtifactJsonSerializer.Deserialize<ScriptArtifact>(artifact.ToJsonString()));

        Assert.Contains(
            exception.Errors,
            error => error.Contains("consecutive, one-based ordering", StringComparison.Ordinal));
    }

    [Fact]
    public void Deserialization_rejects_fields_that_exceed_the_domain_length()
    {
        var artifact = JsonNode.Parse(ReadFixture("topic-v1.json"))!;
        artifact["topic"] = new string('x', 513);

        var exception = Assert.Throws<ArtifactContractException>(
            () => ArtifactJsonSerializer.Deserialize<TopicArtifact>(artifact.ToJsonString()));

        Assert.Contains("Topic cannot exceed 512 characters.", exception.Errors);
    }

    [Fact]
    public void Deserialization_rejects_unknown_fields_to_prevent_silent_schema_drift()
    {
        var artifact = JsonNode.Parse(ReadFixture("topic-v1.json"))!;
        artifact["unexpected"] = "not part of this schema";

        var exception = Assert.Throws<ArtifactContractException>(
            () => ArtifactJsonSerializer.Deserialize<TopicArtifact>(artifact.ToJsonString()));

        Assert.Contains("Artifact JSON is invalid", exception.Errors.Single());
    }

    private static string ReadFixture(string fixtureName) =>
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Domain", "Fixtures", fixtureName));

    private static IArtifactDocument DeserializeFixture(string fixtureName) =>
        fixtureName switch
        {
            "topic-v1.json" => ArtifactJsonSerializer.Deserialize<TopicArtifact>(ReadFixture(fixtureName)),
            "research-v1.json" => ArtifactJsonSerializer.Deserialize<ResearchArtifact>(ReadFixture(fixtureName)),
            "script-v1.json" => ArtifactJsonSerializer.Deserialize<ScriptArtifact>(ReadFixture(fixtureName)),
            "script-review-v1.json" => ArtifactJsonSerializer.Deserialize<ScriptReviewArtifact>(ReadFixture(fixtureName)),
            "publication-metadata-v1.json" =>
                ArtifactJsonSerializer.Deserialize<PublicationMetadataArtifact>(ReadFixture(fixtureName)),
            _ => throw new ArgumentOutOfRangeException(nameof(fixtureName))
        };

    private static string SerializeArtifact(IArtifactDocument artifact) =>
        artifact switch
        {
            TopicArtifact topic => ArtifactJsonSerializer.Serialize(topic),
            ResearchArtifact research => ArtifactJsonSerializer.Serialize(research),
            ScriptArtifact script => ArtifactJsonSerializer.Serialize(script),
            ScriptReviewArtifact review => ArtifactJsonSerializer.Serialize(review),
            PublicationMetadataArtifact metadata => ArtifactJsonSerializer.Serialize(metadata),
            _ => throw new ArgumentOutOfRangeException(nameof(artifact))
        };

    private static IArtifactDocument DeserializeArtifact(string fixtureName, string json) =>
        fixtureName switch
        {
            "topic-v1.json" => ArtifactJsonSerializer.Deserialize<TopicArtifact>(json),
            "research-v1.json" => ArtifactJsonSerializer.Deserialize<ResearchArtifact>(json),
            "script-v1.json" => ArtifactJsonSerializer.Deserialize<ScriptArtifact>(json),
            "script-review-v1.json" => ArtifactJsonSerializer.Deserialize<ScriptReviewArtifact>(json),
            "publication-metadata-v1.json" => ArtifactJsonSerializer.Deserialize<PublicationMetadataArtifact>(json),
            _ => throw new ArgumentOutOfRangeException(nameof(fixtureName))
        };
}
