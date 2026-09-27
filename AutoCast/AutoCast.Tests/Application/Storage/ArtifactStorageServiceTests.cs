using System.Text;
using System.Text.Json.Nodes;
using AutoCast.Application.Storage;
using AutoCast.Domain.Artifacts;
using AutoCast.Infrastructure.Storage;
using AutoCast.Providers.Common;
using AutoCast.Providers.Storage;

namespace AutoCast.Tests.Application.Storage;

public sealed class ArtifactStorageServiceTests : IDisposable
{
    private readonly string _root;
    private readonly IAssetStorage _assetStorage;
    private readonly IArtifactStorage _artifactStorage;

    public ArtifactStorageServiceTests()
    {
        _root = Path.Combine(Path.GetTempPath(), $"autocast-artifact-storage-{Guid.NewGuid():N}");
        _assetStorage = new LocalFileSystemAssetStorage(_root);
        _artifactStorage = new ArtifactStorageService(_assetStorage);
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    [Theory]
    [InlineData("topic-v1.json", "topic.json")]
    [InlineData("research-v1.json", "research.json")]
    [InlineData("script-v1.json", "script.json")]
    [InlineData("script-review-v1.json", "script-review.json")]
    [InlineData("publication-metadata-v1.json", "metadata.json")]
    public async Task Each_artifact_type_round_trips_through_persist_and_read(string fixtureName, string canonicalFileName)
    {
        var path = $"channels/c1/productions/p1/{canonicalFileName}";
        var originalJson = ReadFixture(fixtureName);

        switch (fixtureName)
        {
            case "topic-v1.json":
                await AssertRoundTripsAsync<TopicArtifact>(path, originalJson);
                break;
            case "research-v1.json":
                await AssertRoundTripsAsync<ResearchArtifact>(path, originalJson);
                break;
            case "script-v1.json":
                await AssertRoundTripsAsync<ScriptArtifact>(path, originalJson);
                break;
            case "script-review-v1.json":
                await AssertRoundTripsAsync<ScriptReviewArtifact>(path, originalJson);
                break;
            case "publication-metadata-v1.json":
                await AssertRoundTripsAsync<PublicationMetadataArtifact>(path, originalJson);
                break;
        }
    }

    [Fact]
    public async Task A_retry_that_persists_byte_identical_json_reuses_the_existing_blob()
    {
        const string path = "channels/c1/productions/p1/topic.json";
        var artifact = ArtifactJsonSerializer.Deserialize<TopicArtifact>(ReadFixture("topic-v1.json"));

        var first = await _artifactStorage.PersistAsync(path, artifact, Options(), CancellationToken.None);
        var retry = await _artifactStorage.PersistAsync(path, artifact, Options(), CancellationToken.None);

        Assert.True(first.IsSuccess);
        Assert.True(retry.IsSuccess);
        Assert.Equal(AssetUploadOutcome.Created, first.Value!.Outcome);
        Assert.Equal(AssetUploadOutcome.AlreadyExists, retry.Value!.Outcome);
        Assert.Equal(first.Value.Sha256Checksum, retry.Value.Sha256Checksum);
    }

    [Fact]
    public async Task Reading_a_path_whose_content_does_not_match_the_expected_checksum_fails_explicitly()
    {
        const string path = "channels/c1/productions/p1/topic.json";
        var artifact = ArtifactJsonSerializer.Deserialize<TopicArtifact>(ReadFixture("topic-v1.json"));
        await _artifactStorage.PersistAsync(path, artifact, Options(), CancellationToken.None);

        var result = await _artifactStorage.ReadAsync<TopicArtifact>(
            path, new string('0', 64), Options(), CancellationToken.None);

        Assert.False(result.IsSuccess);
        Assert.Equal(ProviderFailureCategory.Validation, result.Failure!.Category);
    }

    [Fact]
    public async Task Reading_content_with_an_unsupported_schema_version_fails_explicitly_rather_than_being_swallowed()
    {
        const string path = "channels/c1/productions/p1/topic.json";
        var node = JsonNode.Parse(ReadFixture("topic-v1.json"))!;
        node["schemaVersion"] = 2;
        var invalidJson = node.ToJsonString();

        var checksum = await UploadRawAsync(path, invalidJson);

        var result = await _artifactStorage.ReadAsync<TopicArtifact>(path, checksum, Options(), CancellationToken.None);

        Assert.False(result.IsSuccess);
        Assert.Equal(ProviderFailureCategory.Validation, result.Failure!.Category);
        Assert.Contains("schemaVersion must be 1", result.Failure.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Reading_content_that_violates_a_business_rule_fails_explicitly_rather_than_being_swallowed()
    {
        const string path = "channels/c1/productions/p1/topic.json";
        var node = JsonNode.Parse(ReadFixture("topic-v1.json"))!;
        node["topic"] = new string('x', 513);
        var invalidJson = node.ToJsonString();

        var checksum = await UploadRawAsync(path, invalidJson);

        var result = await _artifactStorage.ReadAsync<TopicArtifact>(path, checksum, Options(), CancellationToken.None);

        Assert.False(result.IsSuccess);
        Assert.Equal(ProviderFailureCategory.Validation, result.Failure!.Category);
        Assert.Contains("Topic cannot exceed 512 characters", result.Failure.Message, StringComparison.Ordinal);
    }

    private async Task AssertRoundTripsAsync<TArtifact>(string path, string originalJson)
        where TArtifact : class, IArtifactDocument
    {
        var artifact = ArtifactJsonSerializer.Deserialize<TArtifact>(originalJson);

        var persisted = await _artifactStorage.PersistAsync(path, artifact, Options(), CancellationToken.None);
        Assert.True(persisted.IsSuccess, persisted.Failure?.Message);

        var read = await _artifactStorage.ReadAsync<TArtifact>(
            path, persisted.Value!.Sha256Checksum, Options(), CancellationToken.None);
        Assert.True(read.IsSuccess, read.Failure?.Message);

        var roundTripped = ArtifactJsonSerializer.Serialize(read.Value!);
        var original = ArtifactJsonSerializer.Serialize(artifact);
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(original), JsonNode.Parse(roundTripped)));
    }

    private async Task<string> UploadRawAsync(string path, string json)
    {
        await using var content = new MemoryStream(Encoding.UTF8.GetBytes(json));
        var outcome = await _assetStorage.UploadAsync(
            new AssetUploadRequest { CanonicalPath = path, Content = content, MediaType = "application/json" },
            Options(),
            CancellationToken.None);
        Assert.True(outcome.IsSuccess, outcome.Failure?.Message);
        return outcome.Value!.Sha256Checksum;
    }

    private static ProviderCallOptions Options() => ProviderCallOptions.Create(TimeSpan.FromSeconds(30));

    private static string ReadFixture(string fixtureName) =>
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Domain", "Fixtures", fixtureName));
}
