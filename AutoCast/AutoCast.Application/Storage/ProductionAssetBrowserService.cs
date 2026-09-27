using AutoCast.Application.Abstractions;
using AutoCast.Domain.Productions;
using AutoCast.Providers.Common;
using AutoCast.Providers.Storage;

namespace AutoCast.Application.Storage;

/// <summary>Default <see cref="IProductionAssetBrowserService"/> implementation.</summary>
public sealed class ProductionAssetBrowserService(
    IWorkflowExecutionRepository workflowExecutionRepository,
    IChannelRepository channelRepository,
    IAssetStorage assetStorage) : IProductionAssetBrowserService
{
    private readonly IWorkflowExecutionRepository _workflowExecutionRepository =
        workflowExecutionRepository ?? throw new ArgumentNullException(nameof(workflowExecutionRepository));

    private readonly IChannelRepository _channelRepository =
        channelRepository ?? throw new ArgumentNullException(nameof(channelRepository));

    private readonly IAssetStorage _assetStorage = assetStorage ?? throw new ArgumentNullException(nameof(assetStorage));

    /// <inheritdoc />
    public async Task<IReadOnlyList<ProductionAssetSummary>> ListAssetsAsync(
        Guid productionId, string actorUserId, ProviderCallOptions options, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(options);
        var production = await LoadAuthorizedProductionAsync(productionId, actorUserId, cancellationToken).ConfigureAwait(false);

        var replacedAssetIds = production.Assets
            .Where(asset => asset.ReplacesAssetId.HasValue)
            .Select(asset => asset.ReplacesAssetId!.Value)
            .ToHashSet();

        var summaries = await Task.WhenAll(production.Assets
            .OrderBy(asset => asset.Kind)
            .ThenBy(asset => asset.SceneId)
            .ThenByDescending(asset => asset.VersionNumber)
            .Select(asset => SummarizeAsync(asset, replacedAssetIds.Contains(asset.Id), options, cancellationToken)))
            .ConfigureAwait(false);

        return summaries;
    }

    /// <inheritdoc />
    public async Task<ProductionAssetDownload> DownloadAsync(
        Guid productionId, Guid assetId, string actorUserId, ProviderCallOptions options, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(options);
        var production = await LoadAuthorizedProductionAsync(productionId, actorUserId, cancellationToken).ConfigureAwait(false);

        var asset = production.Assets.FirstOrDefault(candidate => candidate.Id == assetId);
        if (asset is null)
        {
            // Indistinguishable from an unknown/unauthorized production: an asset ID that does not
            // belong to this production must not reveal whether it belongs to someone else's.
            throw new ProductionNotFoundException();
        }

        var outcome = await _assetStorage
            .DownloadAsync(asset.Uri, asset.Sha256Checksum, options, cancellationToken)
            .ConfigureAwait(false);

        return outcome.Match(
            (value, _) => new ProductionAssetDownload
            {
                Status = ProductionAssetDownloadStatus.Success,
                Content = value.Content,
                FileName = FileNameOf(asset.Uri),
                MediaType = value.MediaType,
                SizeBytes = value.SizeBytes
            },
            failure => new ProductionAssetDownload
            {
                Status = failure.Category switch
                {
                    ProviderFailureCategory.Validation => ProductionAssetDownloadStatus.Corrupt,
                    ProviderFailureCategory.Permanent => ProductionAssetDownloadStatus.Missing,
                    _ => ProductionAssetDownloadStatus.Unavailable
                },
                Detail = failure.Category switch
                {
                    ProviderFailureCategory.Validation => "This asset's content failed integrity verification and cannot be downloaded.",
                    ProviderFailureCategory.Permanent => "This asset's content is missing from storage.",
                    _ => "Asset storage is temporarily unavailable. Try again shortly."
                }
            });
    }

    private async Task<ProductionAssetSummary> SummarizeAsync(
        ProductionAsset asset, bool isSuperseded, ProviderCallOptions options, CancellationToken cancellationToken)
    {
        var metadataOutcome = await _assetStorage.GetMetadataAsync(asset.Uri, options, cancellationToken).ConfigureAwait(false);
        var status = metadataOutcome.Match(
            (metadata, _) => !metadata.Exists
                ? ProductionAssetStorageStatus.Missing
                : metadata.Sha256Checksum is not null &&
                  !string.Equals(metadata.Sha256Checksum, asset.Sha256Checksum, StringComparison.OrdinalIgnoreCase)
                    ? ProductionAssetStorageStatus.ChecksumMismatch
                    : ProductionAssetStorageStatus.Available,
            _ => ProductionAssetStorageStatus.Unavailable);

        return new ProductionAssetSummary
        {
            AssetId = asset.Id,
            Kind = asset.Kind,
            CanonicalPath = asset.Uri,
            FileName = FileNameOf(asset.Uri),
            MediaType = asset.MediaType,
            SizeBytes = asset.SizeBytes,
            Sha256Checksum = asset.Sha256Checksum,
            VersionNumber = asset.VersionNumber,
            IsSuperseded = isSuperseded,
            SceneId = asset.SceneId,
            CreatedAtUtc = asset.CreatedAtUtc,
            StorageStatus = status
        };
    }

    private static string FileNameOf(string canonicalPathOrUri)
    {
        var withoutQuery = canonicalPathOrUri.Split('?', '#')[0];
        var lastSegment = withoutQuery[(withoutQuery.LastIndexOf('/') + 1)..];
        return string.IsNullOrEmpty(lastSegment) ? withoutQuery : lastSegment;
    }

    private async Task<Production> LoadAuthorizedProductionAsync(
        Guid productionId, string actorUserId, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(actorUserId);

        var production = await _workflowExecutionRepository
            .FindByProductionIdAsync(productionId, cancellationToken)
            .ConfigureAwait(false);
        if (production is null)
        {
            throw new ProductionNotFoundException();
        }

        var channel = await _channelRepository.FindAsync(production.ChannelId, cancellationToken).ConfigureAwait(false);
        if (channel is null || !string.Equals(channel.OwnerUserId, actorUserId, StringComparison.Ordinal))
        {
            throw new ProductionNotFoundException();
        }

        return production;
    }
}
