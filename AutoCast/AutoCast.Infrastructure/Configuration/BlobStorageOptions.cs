namespace AutoCast.Infrastructure.Configuration;

/// <summary>
/// The backing store selected for <c>IAssetStorage</c> (TASK-STORAGE-01).
/// </summary>
public enum BlobStorageMode
{
    /// <summary>
    /// Store assets on local disk under <see cref="BlobStorageOptions.LocalRootPath"/>. Used for
    /// local development and tests, where no Azure Storage account or Azurite instance is available:
    /// it needs no credential and is fully self-contained.
    /// </summary>
    LocalFileSystem = 1,

    /// <summary>
    /// Store assets in an Azure Blob Storage container, authenticated with a managed identity
    /// (<c>DefaultAzureCredential</c>) in the cloud, or a connection string for local development
    /// against Azurite.
    /// </summary>
    AzureBlob
}

/// <summary>
/// Configuration for the canonical Production-asset store. Required container/account
/// configuration is validated at startup by <see cref="BlobStorageOptionsValidator"/> so a
/// misconfigured deployment fails fast with an actionable, secret-free message rather than at the
/// first upload (TASK-STORAGE-01).
/// </summary>
public sealed class BlobStorageOptions
{
    /// <summary>Gets the fully-qualified configuration section name.</summary>
    public const string SectionName = "BlobStorage";

    /// <summary>The backing store to use. Defaults to <see cref="BlobStorageMode.LocalFileSystem"/> so an environment with no explicit configuration (local development, CI) still starts.</summary>
    public BlobStorageMode Mode { get; set; } = BlobStorageMode.LocalFileSystem;

    /// <summary>
    /// The Azure Storage account's blob service URL (e.g. <c>https://mystorageaccount.blob.core.windows.net/</c>),
    /// used with managed-identity (<c>DefaultAzureCredential</c>) authentication.
    /// Required when <see cref="Mode"/> is <see cref="BlobStorageMode.AzureBlob"/> and
    /// <see cref="ConnectionString"/> is not set.
    /// </summary>
    public string? AccountUrl { get; set; }

    /// <summary>
    /// A full Azure Storage (or Azurite) connection string, for local development against Azurite
    /// where managed identity is unavailable. Never used in a cloud deployment - <see cref="AccountUrl"/>
    /// with managed identity is required there. If both are set, <see cref="ConnectionString"/> wins.
    /// </summary>
    public string? ConnectionString { get; set; }

    /// <summary>
    /// The blob container that holds canonical Production assets. Required when <see cref="Mode"/>
    /// is <see cref="BlobStorageMode.AzureBlob"/>.
    /// </summary>
    public string? ContainerName { get; set; }

    /// <summary>
    /// The local directory root that holds canonical Production assets. Required when
    /// <see cref="Mode"/> is <see cref="BlobStorageMode.LocalFileSystem"/>. Defaults to a
    /// process-relative <c>App_Data/asset-storage</c> folder so local development and CI (this
    /// sandbox has no reachable Azure Storage account or Azurite instance) start with zero
    /// configuration; a production deployment sets <see cref="Mode"/> to
    /// <see cref="BlobStorageMode.AzureBlob"/> instead.
    /// </summary>
    public string? LocalRootPath { get; set; } = "App_Data/asset-storage";
}
