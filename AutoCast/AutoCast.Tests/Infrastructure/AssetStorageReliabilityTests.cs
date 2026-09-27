using System.Security.Cryptography;
using System.Text;
using AutoCast.Domain.Enums;
using AutoCast.Infrastructure.Storage;
using AutoCast.Providers.Common;
using AutoCast.Providers.Storage;
using AutoCast.Tests.Support.Fakes;

namespace AutoCast.Tests.Infrastructure;

/// <summary>
/// TASK-STORAGE-06: consolidates the reliability scenarios not already covered by
/// <c>LocalFileSystemAssetStorageTests</c> (#89) or <c>ProductionAssetBrowserServiceTests</c> (#91) -
/// a storage backend that is temporarily unavailable and then recovers, and an end-to-end
/// version-replacement path proving a superseded version is never overwritten by its replacement.
/// </summary>
public sealed class AssetStorageReliabilityTests : IDisposable
{
    private readonly string _root;
    private readonly LocalFileSystemAssetStorage _realStorage;

    public AssetStorageReliabilityTests()
    {
        _root = Path.Combine(Path.GetTempPath(), $"autocast-asset-reliability-{Guid.NewGuid():N}");
        _realStorage = new LocalFileSystemAssetStorage(_root);
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    [Fact]
    public async Task An_upload_that_fails_while_storage_is_unavailable_leaves_no_partial_state_and_a_later_retry_succeeds()
    {
        var flaky = new FlakyAssetStorage(_realStorage, failureCount: 2);
        var path = "channels/c/productions/p/topic.json";

        var first = await flaky.UploadAsync(Request(path, "content"), Options(), CancellationToken.None);
        var second = await flaky.UploadAsync(Request(path, "content"), Options(), CancellationToken.None);

        Assert.False(first.IsSuccess);
        Assert.Equal(ProviderFailureCategory.Transient, first.Failure!.Category);
        Assert.False(second.IsSuccess);

        // While "down", nothing was ever written - the target path remains cleanly absent.
        var metadataWhileDown = await _realStorage.GetMetadataAsync(path, Options(), CancellationToken.None);
        Assert.True(metadataWhileDown.IsSuccess);
        Assert.False(metadataWhileDown.Value!.Exists);

        // The backend "recovers": the third call (through the same flaky facade) succeeds cleanly.
        var third = await flaky.UploadAsync(Request(path, "content"), Options(), CancellationToken.None);
        Assert.True(third.IsSuccess);
        Assert.Equal(AssetUploadOutcome.Created, third.Value!.Outcome);
        Assert.Equal(2, flaky.FailuresObserved);
    }

    [Fact]
    public async Task A_download_that_fails_while_storage_is_unavailable_recovers_on_retry_without_corrupting_the_stored_content()
    {
        const string path = "channels/c/productions/p/script.json";
        const string content = "{\"script\":true}";
        await _realStorage.UploadAsync(Request(path, content), Options(), CancellationToken.None);

        var flaky = new FlakyAssetStorage(_realStorage, failureCount: 1);
        var failed = await flaky.DownloadAsync(path, Sha256Of(content), Options(), CancellationToken.None);
        Assert.False(failed.IsSuccess);
        Assert.Equal(ProviderFailureCategory.Transient, failed.Failure!.Category);

        var recovered = await flaky.DownloadAsync(path, Sha256Of(content), Options(), CancellationToken.None);
        Assert.True(recovered.IsSuccess);
        try
        {
            using var reader = new StreamReader(recovered.Value!.Content);
            Assert.Equal(content, await reader.ReadToEndAsync());
        }
        finally
        {
            await recovered.Value!.DisposeAsync();
        }
    }

    [Fact]
    public async Task A_superseded_version_is_never_overwritten_when_its_replacement_is_written()
    {
        var channelId = Guid.NewGuid();
        var productionId = Guid.NewGuid();
        var v1Path = ProductionAssetPathBuilder.Build(channelId, productionId, ProductionAssetKind.Script, versionNumber: 1);
        var v2Path = ProductionAssetPathBuilder.Build(channelId, productionId, ProductionAssetKind.Script, versionNumber: 2);

        var v1Upload = await _realStorage.UploadAsync(Request(v1Path, "script version one"), Options(), CancellationToken.None);
        var v2Upload = await _realStorage.UploadAsync(Request(v2Path, "script version two, revised"), Options(), CancellationToken.None);

        Assert.True(v1Upload.IsSuccess);
        Assert.True(v2Upload.IsSuccess);
        Assert.NotEqual(v1Path, v2Path);

        // Both versions remain independently retrievable: writing v2 never touched v1's blob.
        var v1Download = await _realStorage.DownloadAsync(v1Path, v1Upload.Value!.Sha256Checksum, Options(), CancellationToken.None);
        var v2Download = await _realStorage.DownloadAsync(v2Path, v2Upload.Value!.Sha256Checksum, Options(), CancellationToken.None);
        try
        {
            Assert.True(v1Download.IsSuccess);
            Assert.True(v2Download.IsSuccess);

            using var v1Reader = new StreamReader(v1Download.Value!.Content);
            using var v2Reader = new StreamReader(v2Download.Value!.Content);
            Assert.Equal("script version one", await v1Reader.ReadToEndAsync());
            Assert.Equal("script version two, revised", await v2Reader.ReadToEndAsync());
        }
        finally
        {
            if (v1Download.IsSuccess) await v1Download.Value!.DisposeAsync();
            if (v2Download.IsSuccess) await v2Download.Value!.DisposeAsync();
        }
    }

    [Fact]
    public async Task Two_callers_retrying_the_same_upload_concurrently_after_a_shared_outage_both_eventually_succeed_idempotently()
    {
        const string path = "channels/c/productions/p/topic.json";
        const string content = "{\"topic\":\"shared\"}";
        var flaky = new FlakyAssetStorage(_realStorage, failureCount: 1);

        // Two independent callers race to upload identical content; one may observe the simulated
        // outage, but both must end up successful and agreeing on the same checksum once retried.
        async Task<ProviderOutcome<AssetUploadResult>> UploadWithRetryAsync()
        {
            for (var attempt = 0; attempt < 5; attempt++)
            {
                var outcome = await flaky.UploadAsync(Request(path, content), Options(), CancellationToken.None);
                if (outcome.IsSuccess)
                {
                    return outcome;
                }
            }

            throw new InvalidOperationException("Exhausted retries in test.");
        }

        var results = await Task.WhenAll(UploadWithRetryAsync(), UploadWithRetryAsync());

        Assert.All(results, outcome => Assert.True(outcome.IsSuccess));
        Assert.Equal(results[0].Value!.Sha256Checksum, results[1].Value!.Sha256Checksum);
        Assert.Equal(Sha256Of(content), results[0].Value!.Sha256Checksum);
    }

    private static AssetUploadRequest Request(string path, string content) => new()
    {
        CanonicalPath = path,
        Content = new MemoryStream(Encoding.UTF8.GetBytes(content)),
        MediaType = "application/json"
    };

    private static ProviderCallOptions Options() => ProviderCallOptions.Create(TimeSpan.FromSeconds(30));

    private static string Sha256Of(string content) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(content)));
}
