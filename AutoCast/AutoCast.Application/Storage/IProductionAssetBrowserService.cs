using AutoCast.Domain.Enums;
using AutoCast.Providers.Common;

namespace AutoCast.Application.Storage;

/// <summary>The live storage status of one <c>ProductionAsset</c>'s recorded canonical path, checked without downloading its content.</summary>
public enum ProductionAssetStorageStatus
{
    /// <summary>The blob exists and its stored checksum matches the recorded checksum.</summary>
    Available = 1,

    /// <summary>No blob exists at the recorded canonical path (e.g. never uploaded, or swept by retention).</summary>
    Missing,

    /// <summary>A blob exists at the recorded path, but its checksum does not match the recorded one.</summary>
    ChecksumMismatch,

    /// <summary>The storage backend could not be reached to check.</summary>
    Unavailable
}

/// <summary>
/// A read-only, authorization-safe projection of one <c>ProductionAsset</c> for the assets browser
/// (TASK-STORAGE-05). <see cref="CanonicalPath"/> is the relative storage key (never a credential- or
/// query-bearing absolute URI - <c>ProductionAsset.Uri</c> already forbids that shape), safe to show
/// to the production's own owner.
/// </summary>
public sealed record ProductionAssetSummary
{
    public required Guid AssetId { get; init; }
    public required ProductionAssetKind Kind { get; init; }
    public required string CanonicalPath { get; init; }
    public required string FileName { get; init; }
    public required string MediaType { get; init; }
    public required long SizeBytes { get; init; }
    public required string Sha256Checksum { get; init; }
    public required int VersionNumber { get; init; }
    public required bool IsSuperseded { get; init; }
    public required Guid? SceneId { get; init; }
    public required DateTimeOffset CreatedAtUtc { get; init; }
    public required ProductionAssetStorageStatus StorageStatus { get; init; }
}

/// <summary>The outcome of <see cref="IProductionAssetBrowserService.DownloadAsync"/>.</summary>
public enum ProductionAssetDownloadStatus
{
    /// <summary>The content downloaded and verified successfully.</summary>
    Success = 1,

    /// <summary>No blob exists at the asset's recorded canonical path.</summary>
    Missing,

    /// <summary>The downloaded content's checksum does not match the recorded one.</summary>
    Corrupt,

    /// <summary>The storage backend is temporarily unavailable.</summary>
    Unavailable
}

/// <summary>The result of a <see cref="IProductionAssetBrowserService.DownloadAsync"/> call.</summary>
public sealed record ProductionAssetDownload : IAsyncDisposable
{
    public required ProductionAssetDownloadStatus Status { get; init; }

    /// <summary>The downloaded, checksum-verified content; only set when <see cref="Status"/> is <see cref="ProductionAssetDownloadStatus.Success"/>. The caller owns and must dispose it (or dispose this record).</summary>
    public Stream? Content { get; init; }

    public string? FileName { get; init; }
    public string? MediaType { get; init; }
    public long? SizeBytes { get; init; }

    /// <summary>A short, secret-free, user-facing detail for a non-success status.</summary>
    public string? Detail { get; init; }

    /// <inheritdoc />
    public ValueTask DisposeAsync() => Content?.DisposeAsync() ?? ValueTask.CompletedTask;
}

/// <summary>
/// Lists and downloads a Production's canonical assets on behalf of an authenticated user, enforcing
/// that a user can only reach assets for Productions under a Channel they own (TASK-STORAGE-05),
/// using the same indistinguishable-not-found authorization pattern as
/// <c>ChannelService</c>/<c>ChannelReadinessService</c> (<see cref="Abstractions.ProductionNotFoundException"/>).
/// Never exposes a storage URI, account, or credential: only the safe, relative canonical path
/// already carried on <c>ProductionAsset.Uri</c>.
/// </summary>
public interface IProductionAssetBrowserService
{
    /// <summary>
    /// Lists every asset recorded on the given production, each annotated with its live storage
    /// status (<see cref="ProductionAssetStorageStatus"/>), checked without downloading content.
    /// </summary>
    /// <param name="productionId">The production to list assets for.</param>
    /// <param name="actorUserId">The acting user's identifier.</param>
    /// <param name="options">The call timeout and correlation identifier for the underlying storage checks.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The production's assets, ordered by kind then version, newest version first.</returns>
    /// <exception cref="Abstractions.ProductionNotFoundException">
    /// No production with this identifier is visible to <paramref name="actorUserId"/> (missing or not owned).
    /// </exception>
    Task<IReadOnlyList<ProductionAssetSummary>> ListAssetsAsync(
        Guid productionId, string actorUserId, ProviderCallOptions options, CancellationToken cancellationToken);

    /// <summary>
    /// Downloads and checksum-verifies one asset's content.
    /// </summary>
    /// <param name="productionId">The production that owns the asset.</param>
    /// <param name="assetId">The asset to download.</param>
    /// <param name="actorUserId">The acting user's identifier.</param>
    /// <param name="options">The call timeout and correlation identifier.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>A result describing the outcome (success with content, or an explicit missing/corrupt/unavailable status).</returns>
    /// <exception cref="Abstractions.ProductionNotFoundException">
    /// No production with this identifier is visible to <paramref name="actorUserId"/> (missing or
    /// not owned), or <paramref name="assetId"/> does not belong to it - both indistinguishable from
    /// each other and from an unknown production.
    /// </exception>
    Task<ProductionAssetDownload> DownloadAsync(
        Guid productionId, Guid assetId, string actorUserId, ProviderCallOptions options, CancellationToken cancellationToken);
}
