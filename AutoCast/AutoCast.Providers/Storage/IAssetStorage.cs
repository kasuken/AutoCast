using AutoCast.Providers.Common;

namespace AutoCast.Providers.Storage;

/// <summary>
/// Point-in-time metadata for a canonical asset path, without exposing the underlying storage URI
/// or any credential. <see cref="Exists"/> is <see langword="false"/> for a path with no blob (or
/// local file) written yet, rather than a failure: "not found" is an expected, explicit state, not
/// an error (TASK-STORAGE-05's "explicit empty/missing" requirement).
/// </summary>
public sealed record AssetMetadata
{
    /// <summary>Whether a blob (or local file) currently exists at the queried canonical path.</summary>
    public required bool Exists { get; init; }

    /// <summary>The stored MIME content type; <see langword="null"/> when <see cref="Exists"/> is <see langword="false"/>.</summary>
    public string? MediaType { get; init; }

    /// <summary>The stored content length in bytes; <see langword="null"/> when <see cref="Exists"/> is <see langword="false"/>.</summary>
    public long? SizeBytes { get; init; }

    /// <summary>The stored SHA-256 checksum (lowercase hex); <see langword="null"/> when <see cref="Exists"/> is <see langword="false"/>.</summary>
    public string? Sha256Checksum { get; init; }

    /// <summary>The metadata for a path with nothing written to it yet.</summary>
    public static AssetMetadata NotFound { get; } = new() { Exists = false };
}

/// <summary>The result of a completed <see cref="IAssetStorage.UploadAsync"/> call.</summary>
public enum AssetUploadOutcome
{
    /// <summary>No blob existed at the target path; the content given was written.</summary>
    Created = 1,

    /// <summary>
    /// A blob already existed at the target path with a checksum matching the content given: the
    /// call was a no-op, checksum-idempotent retry (TASK-STORAGE-03).
    /// </summary>
    AlreadyExists
}

/// <summary>The inputs to <see cref="IAssetStorage.UploadAsync"/>.</summary>
public sealed record AssetUploadRequest
{
    /// <summary>The canonical, validated storage path to write to (see <see cref="ProductionAssetPathBuilder"/>).</summary>
    public required string CanonicalPath { get; init; }

    /// <summary>
    /// The content to upload. Must support <see cref="Stream.CanSeek"/>: the implementation
    /// computes its SHA-256 checksum first, then rewinds to upload the same bytes, so a
    /// non-seekable stream (e.g. a raw network response body) must be buffered by the caller first.
    /// </summary>
    public required Stream Content { get; init; }

    /// <summary>The MIME content type to record alongside the uploaded content.</summary>
    public required string MediaType { get; init; }
}

/// <summary>The result of a successful <see cref="IAssetStorage.UploadAsync"/> call.</summary>
public sealed record AssetUploadResult
{
    /// <summary>Whether the content was newly written or the call was an idempotent no-op.</summary>
    public required AssetUploadOutcome Outcome { get; init; }

    /// <summary>The SHA-256 checksum (lowercase hex) of the uploaded content.</summary>
    public required string Sha256Checksum { get; init; }

    /// <summary>The size, in bytes, of the uploaded content.</summary>
    public required long SizeBytes { get; init; }
}

/// <summary>The result of a successful <see cref="IAssetStorage.DownloadAsync"/> call.</summary>
public sealed record AssetDownloadResult : IAsyncDisposable
{
    /// <summary>The downloaded content. The caller owns and must dispose this stream.</summary>
    public required Stream Content { get; init; }

    /// <summary>The stored MIME content type.</summary>
    public required string MediaType { get; init; }

    /// <summary>The size, in bytes, of <see cref="Content"/>.</summary>
    public required long SizeBytes { get; init; }

    /// <summary>The verified SHA-256 checksum (lowercase hex) of <see cref="Content"/>.</summary>
    public required string Sha256Checksum { get; init; }

    /// <inheritdoc />
    public ValueTask DisposeAsync() => Content.DisposeAsync();
}

/// <summary>
/// A vendor-neutral abstraction over the canonical Production-asset store (Azure Blob Storage in
/// production; a local-filesystem or Azurite-style double for local development and tests), shaped
/// after the other provider abstractions in this namespace (<c>IVideoGenerator</c>,
/// <c>ILLMProvider</c>): bounded calls returning an explicit <see cref="ProviderOutcome{TValue}"/>
/// rather than letting storage transport exceptions escape uncaught.
/// </summary>
/// <remarks>
/// Upload and download are checksum-idempotent (TASK-STORAGE-03): retrying an upload whose content
/// exactly matches what is already stored at <see cref="AssetUploadRequest.CanonicalPath"/> is a
/// successful no-op; a checksum mismatch against existing content is an explicit failure and never
/// silently overwrites the existing blob - the caller must write a new version to a different
/// canonical path instead (see <see cref="ProductionAssetPathBuilder"/>). A download always verifies
/// that what it read hashes to the checksum the caller expected (normally the checksum recorded on
/// the owning <c>ProductionAsset</c>), surfacing a mismatch as an explicit failure rather than
/// returning corrupted content.
/// </remarks>
public interface IAssetStorage
{
    /// <summary>
    /// Uploads <paramref name="request"/>'s content to its canonical path, computing its SHA-256
    /// checksum client-side first.
    /// </summary>
    /// <param name="request">The canonical path, content, and media type to upload.</param>
    /// <param name="options">The call timeout and correlation identifier.</param>
    /// <param name="cancellationToken">A token to cancel the call.</param>
    /// <returns>
    /// A successful outcome describing whether the content was newly written or already present
    /// with a matching checksum, or a failed outcome - including an explicit failure when a blob
    /// already exists at the path with different content.
    /// </returns>
    Task<ProviderOutcome<AssetUploadResult>> UploadAsync(
        AssetUploadRequest request,
        ProviderCallOptions options,
        CancellationToken cancellationToken);

    /// <summary>
    /// Downloads the content at <paramref name="canonicalPath"/>, verifying it hashes to
    /// <paramref name="expectedSha256Checksum"/>.
    /// </summary>
    /// <param name="canonicalPath">The canonical path to read from.</param>
    /// <param name="expectedSha256Checksum">
    /// The checksum the downloaded content must hash to (normally the checksum recorded on the
    /// owning <c>ProductionAsset</c>); a mismatch is treated as corruption and fails explicitly.
    /// </param>
    /// <param name="options">The call timeout and correlation identifier.</param>
    /// <param name="cancellationToken">A token to cancel the call.</param>
    /// <returns>A successful outcome with the verified content, or a failed outcome (including "not found" and checksum-mismatch cases).</returns>
    Task<ProviderOutcome<AssetDownloadResult>> DownloadAsync(
        string canonicalPath,
        string expectedSha256Checksum,
        ProviderCallOptions options,
        CancellationToken cancellationToken);

    /// <summary>
    /// Reads the metadata (existence, size, media type, checksum) at <paramref name="canonicalPath"/>
    /// without downloading its content.
    /// </summary>
    /// <param name="canonicalPath">The canonical path to query.</param>
    /// <param name="options">The call timeout and correlation identifier.</param>
    /// <param name="cancellationToken">A token to cancel the call.</param>
    /// <returns>A successful outcome with the path's metadata (which reports <see cref="AssetMetadata.Exists"/> as <see langword="false"/> for a missing path rather than failing), or a failed outcome for a genuine storage error.</returns>
    Task<ProviderOutcome<AssetMetadata>> GetMetadataAsync(
        string canonicalPath,
        ProviderCallOptions options,
        CancellationToken cancellationToken);
}
