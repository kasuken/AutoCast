using System.Security.Cryptography;
using Azure;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using AutoCast.Providers.Common;
using AutoCast.Providers.Storage;

namespace AutoCast.Infrastructure.Storage;

/// <summary>
/// The production <see cref="IAssetStorage"/> implementation: an Azure Blob Storage container,
/// authenticated with managed identity (<c>DefaultAzureCredential</c>) in the cloud or a connection
/// string against Azurite for local development (TASK-STORAGE-01). No API key or connection string
/// is ever logged: failures surface only a secret-free status/message via <see cref="ProviderFailure"/>.
/// </summary>
/// <remarks>
/// <para>
/// <b>Idempotency (TASK-STORAGE-03).</b> Upload writes with <see cref="BlobRequestConditions.IfNoneMatch"/>
/// set to <see cref="ETag.All"/> - an atomic "create if it does not already exist" - and records the
/// client-computed SHA-256 checksum in blob metadata. A conflicting write (HTTP 409, <c>BlobAlreadyExists</c>)
/// re-reads the existing blob's recorded checksum: a match makes the call a no-op success, a mismatch
/// fails explicitly without touching the existing blob.
/// </para>
/// <para>
/// <b>Download verification.</b> The downloaded bytes are hashed and compared against the caller's
/// expected checksum before being handed back, never trusting blob metadata alone (metadata could
/// itself have drifted from the bytes through an external tool). The full content is buffered in
/// memory to compute this hash, since the network response stream is not seekable; a future
/// optimization could hash while relaying to the caller instead, but correctness (never returning
/// unverified content) takes priority for this first implementation.
/// </para>
/// </remarks>
public sealed class AzureBlobAssetStorage : IAssetStorage
{
    private const string ProviderName = "AzureBlobAssetStorage";
    private const string ChecksumMetadataKey = "Sha256Checksum";

    private readonly BlobContainerClient _containerClient;

    public AzureBlobAssetStorage(BlobServiceClient blobServiceClient, string containerName)
    {
        ArgumentNullException.ThrowIfNull(blobServiceClient);
        ArgumentException.ThrowIfNullOrWhiteSpace(containerName);
        _containerClient = blobServiceClient.GetBlobContainerClient(containerName);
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

        await _containerClient.CreateIfNotExistsAsync(cancellationToken: cancellationToken).ConfigureAwait(false);

        request.Content.Position = 0;
        var checksum = Convert.ToHexStringLower(await SHA256.HashDataAsync(request.Content, cancellationToken).ConfigureAwait(false));
        request.Content.Position = 0;

        var blobClient = _containerClient.GetBlobClient(request.CanonicalPath);
        var uploadOptions = new BlobUploadOptions
        {
            HttpHeaders = new BlobHttpHeaders { ContentType = request.MediaType },
            Metadata = new Dictionary<string, string> { [ChecksumMetadataKey] = checksum },
            Conditions = new BlobRequestConditions { IfNoneMatch = ETag.All }
        };

        try
        {
            await blobClient.UploadAsync(request.Content, uploadOptions, cancellationToken).ConfigureAwait(false);
            return new AssetUploadResult
            {
                Outcome = AssetUploadOutcome.Created,
                Sha256Checksum = checksum,
                SizeBytes = request.Content.Length
            };
        }
        catch (RequestFailedException exception) when (exception.Status == 409)
        {
            // Lost a race with a prior or concurrent writer: the blob already exists. Resolve by
            // comparing content, never by overwriting (TASK-STORAGE-03).
            var properties = await blobClient.GetPropertiesAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
            properties.Value.Metadata.TryGetValue(ChecksumMetadataKey, out var existingChecksum);
            if (!string.Equals(existingChecksum, checksum, StringComparison.OrdinalIgnoreCase))
            {
                throw new AssetChecksumMismatchException(request.CanonicalPath, existingChecksum ?? "(unknown)", checksum);
            }

            return new AssetUploadResult
            {
                Outcome = AssetUploadOutcome.AlreadyExists,
                Sha256Checksum = existingChecksum!,
                SizeBytes = properties.Value.ContentLength
            };
        }
    }

    private async Task<AssetDownloadResult> DownloadCoreAsync(
        string canonicalPath, string expectedSha256Checksum, CancellationToken cancellationToken)
    {
        var blobClient = _containerClient.GetBlobClient(canonicalPath);
        BlobDownloadResult download;
        try
        {
            download = await blobClient.DownloadContentAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (RequestFailedException exception) when (exception.Status == 404)
        {
            throw new AssetNotFoundException(canonicalPath);
        }

        var content = download.Content.ToArray();
        var checksum = Convert.ToHexStringLower(SHA256.HashData(content));
        if (!string.Equals(checksum, expectedSha256Checksum, StringComparison.OrdinalIgnoreCase))
        {
            throw new AssetChecksumMismatchException(canonicalPath, expectedSha256Checksum, checksum);
        }

        return new AssetDownloadResult
        {
            Content = new MemoryStream(content, writable: false),
            MediaType = download.Details.ContentType,
            SizeBytes = content.LongLength,
            Sha256Checksum = checksum
        };
    }

    private async Task<AssetMetadata> GetMetadataCoreAsync(string canonicalPath, CancellationToken cancellationToken)
    {
        var blobClient = _containerClient.GetBlobClient(canonicalPath);
        try
        {
            var properties = await blobClient.GetPropertiesAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
            properties.Value.Metadata.TryGetValue(ChecksumMetadataKey, out var checksum);
            return new AssetMetadata
            {
                Exists = true,
                MediaType = properties.Value.ContentType,
                SizeBytes = properties.Value.ContentLength,
                Sha256Checksum = checksum
            };
        }
        catch (RequestFailedException exception) when (exception.Status == 404)
        {
            return AssetMetadata.NotFound;
        }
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
        RequestFailedException { Status: 401 or 403 } => ProviderFailure.Create(
            ProviderFailureCategory.Configuration,
            ProviderName,
            "Authentication to Azure Blob Storage failed; check the configured managed identity or connection string.",
            correlationId,
            DateTimeOffset.UtcNow),
        RequestFailedException { Status: 429 } => ProviderFailure.Create(
            ProviderFailureCategory.RateLimited,
            ProviderName,
            "Azure Blob Storage rate-limited the request.",
            correlationId,
            DateTimeOffset.UtcNow),
        RequestFailedException { Status: >= 500 } => ProviderFailure.Create(
            ProviderFailureCategory.Transient,
            ProviderName,
            "Azure Blob Storage returned a transient server error.",
            correlationId,
            DateTimeOffset.UtcNow),
        RequestFailedException => ProviderFailure.Create(
            ProviderFailureCategory.Permanent,
            ProviderName,
            "Azure Blob Storage rejected the request.",
            correlationId,
            DateTimeOffset.UtcNow),
        _ => null
    };
}
