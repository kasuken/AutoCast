using AutoCast.Providers.Common;
using AutoCast.Providers.Storage;

namespace AutoCast.Tests.Support.Fakes;

/// <summary>
/// An <see cref="IAssetStorage"/> decorator that fails the first <c>failureCount</c> calls to each
/// operation with a <see cref="ProviderFailureCategory.Transient"/> failure before delegating to the
/// wrapped storage, simulating a storage backend that is temporarily unavailable and then recovers
/// (TASK-STORAGE-06). The wrapped storage's own state is untouched by a simulated failure: nothing
/// is written, so a subsequent successful retry observes a clean, recoverable target path.
/// </summary>
public sealed class FlakyAssetStorage(IAssetStorage inner, int failureCount) : IAssetStorage
{
    private readonly IAssetStorage _inner = inner ?? throw new ArgumentNullException(nameof(inner));
    private int _remainingFailures = failureCount;

    /// <summary>The number of calls (across every operation) this double has failed so far.</summary>
    public int FailuresObserved { get; private set; }

    public Task<ProviderOutcome<AssetUploadResult>> UploadAsync(
        AssetUploadRequest request, ProviderCallOptions options, CancellationToken cancellationToken) =>
        MaybeFailAsync(() => _inner.UploadAsync(request, options, cancellationToken), options);

    public Task<ProviderOutcome<AssetDownloadResult>> DownloadAsync(
        string canonicalPath, string expectedSha256Checksum, ProviderCallOptions options, CancellationToken cancellationToken) =>
        MaybeFailAsync(() => _inner.DownloadAsync(canonicalPath, expectedSha256Checksum, options, cancellationToken), options);

    public Task<ProviderOutcome<AssetMetadata>> GetMetadataAsync(
        string canonicalPath, ProviderCallOptions options, CancellationToken cancellationToken) =>
        MaybeFailAsync(() => _inner.GetMetadataAsync(canonicalPath, options, cancellationToken), options);

    private async Task<ProviderOutcome<TValue>> MaybeFailAsync<TValue>(
        Func<Task<ProviderOutcome<TValue>>> operation, ProviderCallOptions options)
    {
        if (Interlocked.Decrement(ref _remainingFailures) >= 0)
        {
            FailuresObserved++;
            return ProviderOutcome<TValue>.Failed(ProviderFailure.Create(
                ProviderFailureCategory.Transient,
                "FlakyAssetStorage",
                "Simulated storage outage.",
                options.CorrelationId,
                DateTimeOffset.UtcNow));
        }

        return await operation().ConfigureAwait(false);
    }
}
