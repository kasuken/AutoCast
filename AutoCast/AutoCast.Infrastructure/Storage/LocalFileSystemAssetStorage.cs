using System.Security.Cryptography;
using System.Text.Json;
using AutoCast.Providers.Common;
using AutoCast.Providers.Storage;

namespace AutoCast.Infrastructure.Storage;

/// <summary>
/// A local-disk-backed <see cref="IAssetStorage"/> implementation used for local development and
/// tests, where no Azure Storage account or Azurite instance is available: it needs no credential
/// and is fully self-contained (TASK-STORAGE-01's "documented local/dev credential" fallback).
/// </summary>
/// <remarks>
/// <para>
/// <b>Atomicity.</b> A write never mutates the target path in place: content is first written in
/// full to a private temporary file under <c>.tmp/</c>, then moved into place with
/// <see cref="File.Move(string, string)"/> (which fails if the destination already exists). Content
/// therefore only ever appears at the target path once it is completely written, so a cancelled or
/// interrupted transfer can never leave a truncated file behind for a later reader or retry to trip
/// over (TASK-STORAGE-03, TASK-STORAGE-06).
/// </para>
/// <para>
/// <b>Idempotency.</b> If the move fails because the target already exists (a prior write, or a
/// concurrent writer that won the race), the existing content is read back and hashed; a matching
/// checksum makes the call a no-op success, a mismatch fails explicitly without touching the
/// existing content (TASK-STORAGE-03).
/// </para>
/// <para>
/// <b>Metadata.</b> The media type and checksum recorded at upload time are kept in a JSON sidecar
/// file (<c>{target}.meta.json</c>) alongside the content, since a plain filesystem has no built-in
/// equivalent of Blob Storage's per-blob metadata dictionary. If the sidecar is ever missing or
/// unreadable, checksum and size are recomputed directly from the content bytes (always the
/// authoritative source for verification) and the media type falls back to
/// <c>application/octet-stream</c>.
/// </para>
/// </remarks>
public sealed class LocalFileSystemAssetStorage : IAssetStorage
{
    private const string ProviderName = "LocalFileSystemAssetStorage";
    private const string MetadataSuffix = ".meta.json";

    private readonly string _rootPath;

    /// <param name="rootPath">The local directory root that holds canonical Production assets. Created if it does not already exist.</param>
    public LocalFileSystemAssetStorage(string rootPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(rootPath);
        _rootPath = Path.GetFullPath(rootPath);
        Directory.CreateDirectory(_rootPath);
    }

    /// <inheritdoc />
    public Task<ProviderOutcome<AssetUploadResult>> UploadAsync(
        AssetUploadRequest request, ProviderCallOptions options, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(options);

        return AssetStorageCallExecutor.ExecuteAsync(
            ProviderName,
            options,
            token => UploadCoreAsync(request, token),
            exception => MapException(exception, options.CorrelationId),
            cancellationToken);
    }

    /// <inheritdoc />
    public Task<ProviderOutcome<AssetDownloadResult>> DownloadAsync(
        string canonicalPath, string expectedSha256Checksum, ProviderCallOptions options, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(canonicalPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(expectedSha256Checksum);
        ArgumentNullException.ThrowIfNull(options);

        return AssetStorageCallExecutor.ExecuteAsync(
            ProviderName,
            options,
            token => DownloadCoreAsync(canonicalPath, expectedSha256Checksum, token),
            exception => MapException(exception, options.CorrelationId),
            cancellationToken);
    }

    /// <inheritdoc />
    public Task<ProviderOutcome<AssetMetadata>> GetMetadataAsync(
        string canonicalPath, ProviderCallOptions options, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(canonicalPath);
        ArgumentNullException.ThrowIfNull(options);

        return AssetStorageCallExecutor.ExecuteAsync(
            ProviderName,
            options,
            token => GetMetadataCoreAsync(canonicalPath, token),
            exception => MapException(exception, options.CorrelationId),
            cancellationToken);
    }

    private async Task<AssetUploadResult> UploadCoreAsync(AssetUploadRequest request, CancellationToken cancellationToken)
    {
        if (!request.Content.CanSeek)
        {
            throw new ArgumentException(
                "The upload content stream must support seeking so its checksum can be computed before it is written.",
                nameof(request));
        }

        var targetPath = ResolvePath(request.CanonicalPath);
        Directory.CreateDirectory(Path.GetDirectoryName(targetPath)!);

        request.Content.Position = 0;
        var checksum = Convert.ToHexStringLower(await SHA256.HashDataAsync(request.Content, cancellationToken).ConfigureAwait(false));
        request.Content.Position = 0;

        var tempDirectory = Path.Combine(_rootPath, ".tmp");
        Directory.CreateDirectory(tempDirectory);
        var tempPath = Path.Combine(tempDirectory, $"{Guid.NewGuid():N}.tmp");

        long sizeBytes;
        try
        {
            await using (var tempStream = new FileStream(
                tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, bufferSize: 81920, useAsync: true))
            {
                await request.Content.CopyToAsync(tempStream, cancellationToken).ConfigureAwait(false);
                sizeBytes = tempStream.Length;
            }

            try
            {
                File.Move(tempPath, targetPath);
            }
            catch (IOException) when (File.Exists(targetPath))
            {
                // Lost a race with a prior or concurrent writer: the target already exists. Resolve
                // by comparing content, never by overwriting (TASK-STORAGE-03).
                var (existingChecksum, existingSize) = await HashExistingFileAsync(targetPath, cancellationToken).ConfigureAwait(false);
                if (!string.Equals(existingChecksum, checksum, StringComparison.Ordinal))
                {
                    throw new AssetChecksumMismatchException(request.CanonicalPath, existingChecksum, checksum);
                }

                return new AssetUploadResult
                {
                    Outcome = AssetUploadOutcome.AlreadyExists,
                    Sha256Checksum = existingChecksum,
                    SizeBytes = existingSize
                };
            }
        }
        finally
        {
            if (File.Exists(tempPath))
            {
                File.Delete(tempPath);
            }
        }

        await WriteMetadataAsync(targetPath, request.MediaType, checksum, sizeBytes, cancellationToken).ConfigureAwait(false);
        return new AssetUploadResult { Outcome = AssetUploadOutcome.Created, Sha256Checksum = checksum, SizeBytes = sizeBytes };
    }

    private async Task<AssetDownloadResult> DownloadCoreAsync(
        string canonicalPath, string expectedSha256Checksum, CancellationToken cancellationToken)
    {
        var targetPath = ResolvePath(canonicalPath);
        if (!File.Exists(targetPath))
        {
            throw new AssetNotFoundException(canonicalPath);
        }

        var stream = new FileStream(
            targetPath, FileMode.Open, FileAccess.Read, FileShare.Read, bufferSize: 81920, useAsync: true);
        try
        {
            var checksum = Convert.ToHexStringLower(await SHA256.HashDataAsync(stream, cancellationToken).ConfigureAwait(false));
            if (!string.Equals(checksum, expectedSha256Checksum, StringComparison.OrdinalIgnoreCase))
            {
                throw new AssetChecksumMismatchException(canonicalPath, expectedSha256Checksum, checksum);
            }

            stream.Position = 0;
            var metadata = await ReadMetadataAsync(targetPath, cancellationToken).ConfigureAwait(false);
            var result = new AssetDownloadResult
            {
                Content = stream,
                MediaType = metadata?.MediaType ?? "application/octet-stream",
                SizeBytes = stream.Length,
                Sha256Checksum = checksum
            };
            stream = null; // Ownership transfers to the caller via the result.
            return result;
        }
        finally
        {
            if (stream is not null)
            {
                await stream.DisposeAsync().ConfigureAwait(false);
            }
        }
    }

    private async Task<AssetMetadata> GetMetadataCoreAsync(string canonicalPath, CancellationToken cancellationToken)
    {
        var targetPath = ResolvePath(canonicalPath);
        if (!File.Exists(targetPath))
        {
            return AssetMetadata.NotFound;
        }

        var metadata = await ReadMetadataAsync(targetPath, cancellationToken).ConfigureAwait(false);
        if (metadata is not null)
        {
            return new AssetMetadata
            {
                Exists = true,
                MediaType = metadata.MediaType,
                SizeBytes = metadata.SizeBytes,
                Sha256Checksum = metadata.Sha256Checksum
            };
        }

        // The sidecar is missing or unreadable: fall back to hashing the content directly so
        // metadata is still available (if degraded) rather than failing outright.
        var (checksum, sizeBytes) = await HashExistingFileAsync(targetPath, cancellationToken).ConfigureAwait(false);
        return new AssetMetadata
        {
            Exists = true,
            MediaType = "application/octet-stream",
            SizeBytes = sizeBytes,
            Sha256Checksum = checksum
        };
    }

    private static async Task<(string Checksum, long SizeBytes)> HashExistingFileAsync(string path, CancellationToken cancellationToken)
    {
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, bufferSize: 81920, useAsync: true);
        var checksum = Convert.ToHexStringLower(await SHA256.HashDataAsync(stream, cancellationToken).ConfigureAwait(false));
        return (checksum, stream.Length);
    }

    private static async Task WriteMetadataAsync(
        string targetPath, string mediaType, string checksum, long sizeBytes, CancellationToken cancellationToken)
    {
        var record = new LocalAssetMetadataRecord(mediaType, checksum, sizeBytes);
        await File.WriteAllTextAsync(
            targetPath + MetadataSuffix, JsonSerializer.Serialize(record), cancellationToken).ConfigureAwait(false);
    }

    private static async Task<LocalAssetMetadataRecord?> ReadMetadataAsync(string targetPath, CancellationToken cancellationToken)
    {
        var metadataPath = targetPath + MetadataSuffix;
        if (!File.Exists(metadataPath))
        {
            return null;
        }

        try
        {
            var json = await File.ReadAllTextAsync(metadataPath, cancellationToken).ConfigureAwait(false);
            return JsonSerializer.Deserialize<LocalAssetMetadataRecord>(json);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private string ResolvePath(string canonicalPath)
    {
        if (string.IsNullOrWhiteSpace(canonicalPath) ||
            Path.IsPathRooted(canonicalPath) ||
            canonicalPath.Contains("..", StringComparison.Ordinal) ||
            canonicalPath.Contains('\\', StringComparison.Ordinal))
        {
            throw new ArgumentException("The canonical path is not a valid relative storage key.", nameof(canonicalPath));
        }

        var fullPath = Path.GetFullPath(Path.Combine(_rootPath, canonicalPath));
        if (!fullPath.StartsWith(_rootPath + Path.DirectorySeparatorChar, StringComparison.Ordinal))
        {
            // Defense in depth: ProductionAssetPathBuilder can never produce a path that escapes
            // this prefix, but a directly-supplied path is re-checked anyway.
            throw new ArgumentException("The canonical path escapes the asset storage root.", nameof(canonicalPath));
        }

        return fullPath;
    }

    private static ProviderFailure? MapException(Exception exception, Guid correlationId) => exception switch
    {
        AssetNotFoundException notFound => ProviderFailure.Create(
            ProviderFailureCategory.Permanent,
            ProviderName,
            $"No asset exists at path '{notFound.CanonicalPath}'.",
            correlationId,
            DateTimeOffset.UtcNow),
        AssetChecksumMismatchException mismatch => ProviderFailure.Create(
            ProviderFailureCategory.Validation,
            ProviderName,
            $"The content at path '{mismatch.CanonicalPath}' has checksum '{mismatch.ActualChecksum}', which does not match the expected checksum '{mismatch.ExpectedChecksum}'.",
            correlationId,
            DateTimeOffset.UtcNow),
        UnauthorizedAccessException => ProviderFailure.Create(
            ProviderFailureCategory.Configuration,
            ProviderName,
            "The local asset storage root is not accessible; check its file system permissions.",
            correlationId,
            DateTimeOffset.UtcNow),
        IOException => ProviderFailure.Create(
            ProviderFailureCategory.Transient,
            ProviderName,
            "A local file system error occurred while accessing the asset.",
            correlationId,
            DateTimeOffset.UtcNow),
        _ => null
    };

    private sealed record LocalAssetMetadataRecord(string MediaType, string Sha256Checksum, long SizeBytes);
}

/// <summary>Thrown internally to signal that no asset exists at a queried path; translated to a <see cref="ProviderFailure"/> before it ever leaves the storage adapter.</summary>
internal sealed class AssetNotFoundException(string canonicalPath) : Exception($"No asset exists at path '{canonicalPath}'.")
{
    public string CanonicalPath { get; } = canonicalPath;
}

/// <summary>Thrown internally to signal a checksum mismatch; translated to a <see cref="ProviderFailure"/> before it ever leaves the storage adapter.</summary>
internal sealed class AssetChecksumMismatchException(string canonicalPath, string expectedChecksum, string actualChecksum)
    : Exception($"Checksum mismatch at path '{canonicalPath}': expected '{expectedChecksum}', got '{actualChecksum}'.")
{
    public string CanonicalPath { get; } = canonicalPath;
    public string ExpectedChecksum { get; } = expectedChecksum;
    public string ActualChecksum { get; } = actualChecksum;
}
