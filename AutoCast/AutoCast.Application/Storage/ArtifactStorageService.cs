using System.Text;
using AutoCast.Domain.Artifacts;
using AutoCast.Providers.Common;
using AutoCast.Providers.Storage;

namespace AutoCast.Application.Storage;

/// <summary>Default <see cref="IArtifactStorage"/> implementation, layered over <see cref="IAssetStorage"/> and <see cref="ArtifactJsonSerializer"/>.</summary>
public sealed class ArtifactStorageService(IAssetStorage assetStorage) : IArtifactStorage
{
    private const string JsonMediaType = "application/json";
    private const string ProviderName = "ArtifactStorageService";

    private readonly IAssetStorage _assetStorage = assetStorage ?? throw new ArgumentNullException(nameof(assetStorage));

    /// <inheritdoc />
    public async Task<ProviderOutcome<ArtifactPersistResult>> PersistAsync<TArtifact>(
        string canonicalPath,
        TArtifact artifact,
        ProviderCallOptions options,
        CancellationToken cancellationToken)
        where TArtifact : IArtifactDocument
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(canonicalPath);
        ArgumentNullException.ThrowIfNull(artifact);
        ArgumentNullException.ThrowIfNull(options);

        var json = ArtifactJsonSerializer.Serialize(artifact);
        await using var content = new MemoryStream(Encoding.UTF8.GetBytes(json));

        var uploadOutcome = await _assetStorage.UploadAsync(
            new AssetUploadRequest { CanonicalPath = canonicalPath, Content = content, MediaType = JsonMediaType },
            options,
            cancellationToken).ConfigureAwait(false);

        return uploadOutcome.Match(
            (value, _) => ProviderOutcome<ArtifactPersistResult>.Success(new ArtifactPersistResult
            {
                Outcome = value.Outcome,
                CanonicalPath = canonicalPath,
                Sha256Checksum = value.Sha256Checksum,
                SizeBytes = value.SizeBytes
            }),
            failure => ProviderOutcome<ArtifactPersistResult>.Failed(failure));
    }

    /// <inheritdoc />
    public async Task<ProviderOutcome<TArtifact>> ReadAsync<TArtifact>(
        string canonicalPath,
        string expectedSha256Checksum,
        ProviderCallOptions options,
        CancellationToken cancellationToken)
        where TArtifact : class, IArtifactDocument
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(canonicalPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(expectedSha256Checksum);
        ArgumentNullException.ThrowIfNull(options);

        var downloadOutcome = await _assetStorage.DownloadAsync(
            canonicalPath, expectedSha256Checksum, options, cancellationToken).ConfigureAwait(false);

        if (!downloadOutcome.IsSuccess)
        {
            return ProviderOutcome<TArtifact>.Failed(downloadOutcome.Failure!);
        }

        await using var download = downloadOutcome.Value!;
        using var reader = new StreamReader(download.Content, Encoding.UTF8);
        var json = await reader.ReadToEndAsync(cancellationToken).ConfigureAwait(false);

        try
        {
            var artifact = ArtifactJsonSerializer.Deserialize<TArtifact>(json);
            return ProviderOutcome<TArtifact>.Success(artifact);
        }
        catch (ArtifactContractException exception)
        {
            // The deserialized/validated artifact failed schema or business-rule validation: an
            // explicit failure, never swallowed (TASK-STORAGE-04).
            return ProviderOutcome<TArtifact>.Failed(ProviderFailure.Create(
                ProviderFailureCategory.Validation,
                ProviderName,
                "The stored artifact failed contract validation: " + string.Join(' ', exception.Errors),
                options.CorrelationId,
                DateTimeOffset.UtcNow));
        }
    }
}
