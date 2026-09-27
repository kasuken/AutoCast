using AutoCast.Application.Storage;
using AutoCast.Infrastructure.Configuration;
using AutoCast.Infrastructure.Storage;
using AutoCast.Providers.Storage;
using Azure.Identity;
using Azure.Storage.Blobs;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace AutoCast.Infrastructure.DependencyInjection;

/// <summary>
/// Registers the canonical Production-asset store (TASK-STORAGE-01): <see cref="IAssetStorage"/>
/// resolves, at startup, to either <see cref="AzureBlobAssetStorage"/> (managed identity in the
/// cloud, or a connection string for local Azurite) or <see cref="LocalFileSystemAssetStorage"/>
/// (credential-free local development and tests), chosen by <see cref="BlobStorageOptions.Mode"/>.
/// Required configuration for the selected mode is validated eagerly (<c>ValidateOnStart</c>) so a
/// misconfigured deployment fails fast with an actionable, secret-free message rather than at the
/// first upload.
/// </summary>
public static class StorageServiceCollectionExtensions
{
    /// <summary>Adds the <see cref="IAssetStorage"/> registration and its validated configuration.</summary>
    /// <param name="services">The service collection to extend.</param>
    /// <param name="configuration">Application configuration containing the <c>BlobStorage</c> section.</param>
    /// <returns>The service collection for chaining.</returns>
    public static IServiceCollection AddAutoCastAssetStorage(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services.AddSingleton<IValidateOptions<BlobStorageOptions>>(new BlobStorageOptionsValidator());
        services.AddOptions<BlobStorageOptions>()
            .Configure(options => configuration.GetSection(BlobStorageOptions.SectionName).Bind(options))
            .ValidateOnStart();

        services.AddSingleton<IAssetStorage>(serviceProvider =>
        {
            var options = serviceProvider.GetRequiredService<IOptions<BlobStorageOptions>>().Value;
            return options.Mode switch
            {
                BlobStorageMode.LocalFileSystem => new LocalFileSystemAssetStorage(options.LocalRootPath!),
                BlobStorageMode.AzureBlob => new AzureBlobAssetStorage(CreateBlobServiceClient(options), options.ContainerName!),
                _ => throw new InvalidOperationException($"Unsupported blob storage mode '{options.Mode}'.")
            };
        });
        services.AddSingleton<IArtifactStorage, ArtifactStorageService>();
        services.AddScoped<IProductionAssetBrowserService, ProductionAssetBrowserService>();

        return services;
    }

    private static BlobServiceClient CreateBlobServiceClient(BlobStorageOptions options) =>
        !string.IsNullOrWhiteSpace(options.ConnectionString)
            ? new BlobServiceClient(options.ConnectionString)
            : new BlobServiceClient(new Uri(options.AccountUrl!), new DefaultAzureCredential());
}
