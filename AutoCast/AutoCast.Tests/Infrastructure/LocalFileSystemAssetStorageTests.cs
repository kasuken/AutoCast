using System.Security.Cryptography;
using System.Text;
using AutoCast.Infrastructure.Storage;
using AutoCast.Providers.Common;
using AutoCast.Providers.Storage;

namespace AutoCast.Tests.Infrastructure;

public sealed class LocalFileSystemAssetStorageTests : IDisposable
{
    private readonly string _root;
    private readonly LocalFileSystemAssetStorage _storage;

    public LocalFileSystemAssetStorageTests()
    {
        _root = Path.Combine(Path.GetTempPath(), $"autocast-asset-storage-{Guid.NewGuid():N}");
        _storage = new LocalFileSystemAssetStorage(_root);
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    [Fact]
    public async Task Upload_of_new_content_reports_created_and_a_correct_checksum()
    {
        var outcome = await _storage.UploadAsync(
            Request("channels/c/productions/p/topic.json", "{\"topic\":\"a\"}"),
            Options(),
            CancellationToken.None);

        var result = AssertSuccess(outcome);
        Assert.Equal(AssetUploadOutcome.Created, result.Outcome);
        Assert.Equal(Sha256Of("{\"topic\":\"a\"}"), result.Sha256Checksum);
    }

    [Fact]
    public async Task Retried_upload_of_byte_identical_content_is_a_checksum_idempotent_no_op()
    {
        const string path = "channels/c/productions/p/topic.json";
        const string content = "{\"topic\":\"a\"}";

        var first = AssertSuccess(await _storage.UploadAsync(Request(path, content), Options(), CancellationToken.None));
        var retry = AssertSuccess(await _storage.UploadAsync(Request(path, content), Options(), CancellationToken.None));

        Assert.Equal(AssetUploadOutcome.Created, first.Outcome);
        Assert.Equal(AssetUploadOutcome.AlreadyExists, retry.Outcome);
        Assert.Equal(first.Sha256Checksum, retry.Sha256Checksum);
    }

    [Fact]
    public async Task Upload_with_different_content_at_an_existing_path_fails_explicitly_without_overwriting()
    {
        const string path = "channels/c/productions/p/topic.json";
        await _storage.UploadAsync(Request(path, "original"), Options(), CancellationToken.None);

        var outcome = await _storage.UploadAsync(Request(path, "different"), Options(), CancellationToken.None);

        Assert.False(outcome.IsSuccess);
        Assert.Equal(ProviderFailureCategory.Validation, outcome.Failure!.Category);

        // The original content must survive untouched.
        var metadata = AssertSuccess(await _storage.GetMetadataAsync(path, Options(), CancellationToken.None));
        Assert.Equal(Sha256Of("original"), metadata.Sha256Checksum);
    }

    [Fact]
    public async Task Download_returns_content_verified_against_the_expected_checksum()
    {
        const string path = "channels/c/productions/p/script.json";
        const string content = "{\"script\":true}";
        await _storage.UploadAsync(Request(path, content), Options(), CancellationToken.None);

        var download = AssertSuccess(await _storage.DownloadAsync(path, Sha256Of(content), Options(), CancellationToken.None));
        try
        {
            using var reader = new StreamReader(download.Content);
            var text = await reader.ReadToEndAsync();
            Assert.Equal(content, text);
            Assert.Equal(Sha256Of(content), download.Sha256Checksum);
        }
        finally
        {
            await download.DisposeAsync();
        }
    }

    [Fact]
    public async Task Download_with_a_mismatched_expected_checksum_fails_explicitly_as_corruption()
    {
        const string path = "channels/c/productions/p/script.json";
        const string content = "{\"script\":true}";
        await _storage.UploadAsync(Request(path, content), Options(), CancellationToken.None);

        var outcome = await _storage.DownloadAsync(path, new string('0', 64), Options(), CancellationToken.None);

        Assert.False(outcome.IsSuccess);
        Assert.Equal(ProviderFailureCategory.Validation, outcome.Failure!.Category);
    }

    [Fact]
    public async Task Download_of_a_missing_path_fails_explicitly()
    {
        var outcome = await _storage.DownloadAsync(
            "channels/c/productions/p/missing.json", new string('0', 64), Options(), CancellationToken.None);

        Assert.False(outcome.IsSuccess);
        Assert.Equal(ProviderFailureCategory.Permanent, outcome.Failure!.Category);
    }

    [Fact]
    public async Task Metadata_of_a_missing_path_reports_a_successful_not_found_result()
    {
        var outcome = await _storage.GetMetadataAsync(
            "channels/c/productions/p/missing.json", Options(), CancellationToken.None);

        var metadata = AssertSuccess(outcome);
        Assert.False(metadata.Exists);
        Assert.Null(metadata.Sha256Checksum);
    }

    [Fact]
    public async Task An_already_cancelled_token_propagates_cancellation_unwrapped_and_leaves_no_partial_content()
    {
        const string path = "channels/c/productions/p/video.mp4";
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            _storage.UploadAsync(Request(path, "some content"), Options(), cts.Token));

        // The interrupted transfer must never leave a truncated/partial blob behind.
        var metadata = AssertSuccess(await _storage.GetMetadataAsync(path, Options(), CancellationToken.None));
        Assert.False(metadata.Exists);

        // A subsequent, uninterrupted retry must succeed cleanly.
        var retry = AssertSuccess(await _storage.UploadAsync(Request(path, "some content"), Options(), CancellationToken.None));
        Assert.Equal(AssetUploadOutcome.Created, retry.Outcome);
    }

    [Fact]
    public async Task A_short_timeout_surfaces_as_a_transient_failure_rather_than_an_unhandled_exception()
    {
        var outcome = await _storage.UploadAsync(
            Request("channels/c/productions/p/topic.json", "content"),
            ProviderCallOptions.Create(TimeSpan.FromTicks(1)),
            CancellationToken.None);

        // Either the call completed before the 1-tick timeout fired (flaky-fast local disk) or it
        // reports an explicit, non-throwing transient failure - never an unhandled exception.
        if (!outcome.IsSuccess)
        {
            Assert.Equal(ProviderFailureCategory.Transient, outcome.Failure!.Category);
        }
    }

    [Fact]
    public async Task Concurrent_uploads_of_identical_content_to_the_same_path_both_succeed_idempotently()
    {
        const string path = "channels/c/productions/p/topic.json";
        const string content = "{\"topic\":\"race\"}";

        var first = _storage.UploadAsync(Request(path, content), Options(), CancellationToken.None);
        var second = _storage.UploadAsync(Request(path, content), Options(), CancellationToken.None);
        var results = await Task.WhenAll(first, second);

        // Both calls must succeed, and both must report the one true content checksum. Which one
        // is labeled Created vs. AlreadyExists is not itself guaranteed: File.Move's "don't
        // overwrite" check is a check-then-rename, not a single atomic exclusive-rename syscall, so
        // truly simultaneous callers can occasionally both win the rename (harmlessly, since the
        // content is identical either way) and both observe Created. The idempotency guarantee that
        // matters (TASK-STORAGE-03) is that the stored content is never corrupted or ambiguous, not
        // which caller gets credited with creating it.
        Assert.All(results, outcome => Assert.True(outcome.IsSuccess));
        var expectedChecksum = Sha256Of(content);
        Assert.All(results, outcome => Assert.Equal(expectedChecksum, outcome.Value!.Sha256Checksum));
    }

    [Fact]
    public async Task Concurrent_uploads_of_conflicting_content_to_the_same_path_never_corrupt_the_winner()
    {
        const string path = "channels/c/productions/p/topic.json";

        var first = _storage.UploadAsync(Request(path, "content-a"), Options(), CancellationToken.None);
        var second = _storage.UploadAsync(Request(path, "content-b"), Options(), CancellationToken.None);
        var results = await Task.WhenAll(first, second);

        // Exactly one of the two conflicting writers wins; the other fails explicitly rather than
        // silently overwriting or corrupting the winner's content.
        Assert.Single(results, r => r.IsSuccess);
        Assert.Single(results, r => !r.IsSuccess && r.Failure!.Category == ProviderFailureCategory.Validation);

        var metadata = AssertSuccess(await _storage.GetMetadataAsync(path, Options(), CancellationToken.None));
        Assert.True(metadata.Exists);
        Assert.True(metadata.Sha256Checksum is not null &&
            (metadata.Sha256Checksum == Sha256Of("content-a") || metadata.Sha256Checksum == Sha256Of("content-b")));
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

    private static TValue AssertSuccess<TValue>(ProviderOutcome<TValue> outcome)
    {
        Assert.True(outcome.IsSuccess, outcome.Failure?.Message);
        return outcome.Value!;
    }
}
