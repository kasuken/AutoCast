using AutoCast.Infrastructure.Configuration;
using AutoCast.Infrastructure.DependencyInjection;
using AutoCast.Infrastructure.Storage;
using AutoCast.Providers.Storage;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace AutoCast.Tests.Infrastructure;

public sealed class BlobStorageOptionsValidationTests
{
    [Fact]
    public void Default_configuration_starts_with_credential_free_local_file_system_storage()
    {
        using var services = CreateServices([]);

        var options = services.GetRequiredService<IOptions<BlobStorageOptions>>().Value;

        Assert.Equal(BlobStorageMode.LocalFileSystem, options.Mode);
        Assert.False(string.IsNullOrWhiteSpace(options.LocalRootPath));
    }

    [Fact]
    public void Local_file_system_mode_without_a_root_path_fails_with_an_actionable_message()
    {
        using var services = CreateServices(new Dictionary<string, string?>
        {
            ["BlobStorage:Mode"] = "LocalFileSystem",
            ["BlobStorage:LocalRootPath"] = string.Empty
        });

        var exception = Assert.Throws<OptionsValidationException>(
            () => services.GetRequiredService<IOptions<BlobStorageOptions>>().Value);

        Assert.Contains(nameof(BlobStorageOptions.LocalRootPath), exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Azure_blob_mode_without_an_account_url_or_connection_string_fails_with_an_actionable_message()
    {
        using var services = CreateServices(new Dictionary<string, string?>
        {
            ["BlobStorage:Mode"] = "AzureBlob",
            ["BlobStorage:ContainerName"] = "assets"
        });

        var exception = Assert.Throws<OptionsValidationException>(
            () => services.GetRequiredService<IOptions<BlobStorageOptions>>().Value);

        Assert.Contains(nameof(BlobStorageOptions.AccountUrl), exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Azure_blob_mode_without_a_container_name_fails_with_an_actionable_message()
    {
        using var services = CreateServices(new Dictionary<string, string?>
        {
            ["BlobStorage:Mode"] = "AzureBlob",
            ["BlobStorage:AccountUrl"] = "https://example.blob.core.windows.net/"
        });

        var exception = Assert.Throws<OptionsValidationException>(
            () => services.GetRequiredService<IOptions<BlobStorageOptions>>().Value);

        Assert.Contains(nameof(BlobStorageOptions.ContainerName), exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Azure_blob_mode_with_a_non_https_account_url_fails_without_requiring_network_access()
    {
        using var services = CreateServices(new Dictionary<string, string?>
        {
            ["BlobStorage:Mode"] = "AzureBlob",
            ["BlobStorage:AccountUrl"] = "http://example.blob.core.windows.net/",
            ["BlobStorage:ContainerName"] = "assets"
        });

        var exception = Assert.Throws<OptionsValidationException>(
            () => services.GetRequiredService<IOptions<BlobStorageOptions>>().Value);

        Assert.Contains(nameof(BlobStorageOptions.AccountUrl), exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Malformed_azure_connection_string_configuration_never_echoes_its_value()
    {
        const string secret = "AccountKey=do-not-echo-this-value";
        using var services = CreateServices(new Dictionary<string, string?>
        {
            ["BlobStorage:Mode"] = "AzureBlob",
            ["BlobStorage:ConnectionString"] = secret
            // ContainerName deliberately omitted so validation fails and we can assert on the message.
        });

        var exception = Assert.Throws<OptionsValidationException>(
            () => services.GetRequiredService<IOptions<BlobStorageOptions>>().Value);

        Assert.DoesNotContain(secret, exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Azure_blob_mode_with_valid_configuration_resolves_without_touching_the_network()
    {
        // Registering IAssetStorage must never itself attempt a network call (it is a lazy
        // singleton factory): resolving it here, with no reachable Azure endpoint in this sandbox,
        // must still succeed.
        using var services = CreateServices(new Dictionary<string, string?>
        {
            ["BlobStorage:Mode"] = "AzureBlob",
            ["BlobStorage:AccountUrl"] = "https://example.blob.core.windows.net/",
            ["BlobStorage:ContainerName"] = "assets"
        });

        var storage = services.GetRequiredService<IAssetStorage>();

        Assert.IsType<AzureBlobAssetStorage>(storage);
    }

    private static ServiceProvider CreateServices(Dictionary<string, string?> configurationValues)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(configurationValues)
            .Build();

        var services = new ServiceCollection();
        services.AddAutoCastAssetStorage(configuration);
        return services.BuildServiceProvider();
    }
}
