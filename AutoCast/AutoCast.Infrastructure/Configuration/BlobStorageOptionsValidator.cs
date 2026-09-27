using Microsoft.Extensions.Options;

namespace AutoCast.Infrastructure.Configuration;

internal sealed class BlobStorageOptionsValidator : IValidateOptions<BlobStorageOptions>
{
    public ValidateOptionsResult Validate(string? name, BlobStorageOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        if (!Enum.IsDefined(options.Mode))
        {
            return ValidateOptionsResult.Fail(
                $"Configuration '{BlobStorageOptions.SectionName}:{nameof(BlobStorageOptions.Mode)}' must be '{BlobStorageMode.LocalFileSystem}' or '{BlobStorageMode.AzureBlob}'.");
        }

        return options.Mode switch
        {
            BlobStorageMode.AzureBlob => ValidateAzureBlob(options),
            BlobStorageMode.LocalFileSystem => ValidateLocalFileSystem(options),
            _ => ValidateOptionsResult.Success
        };
    }

    private static ValidateOptionsResult ValidateAzureBlob(BlobStorageOptions options)
    {
        // Never echo the connection string back in a failure message: it can carry an account key.
        if (string.IsNullOrWhiteSpace(options.ConnectionString) && string.IsNullOrWhiteSpace(options.AccountUrl))
        {
            return ValidateOptionsResult.Fail(
                $"Configuration '{BlobStorageOptions.SectionName}:{nameof(BlobStorageOptions.AccountUrl)}' (for managed-identity authentication) " +
                $"or '{BlobStorageOptions.SectionName}:{nameof(BlobStorageOptions.ConnectionString)}' (for local Azurite development) is required when " +
                $"'{BlobStorageOptions.SectionName}:{nameof(BlobStorageOptions.Mode)}' is '{BlobStorageMode.AzureBlob}'.");
        }

        if (string.IsNullOrWhiteSpace(options.ConnectionString) &&
            (!Uri.TryCreate(options.AccountUrl, UriKind.Absolute, out var accountUri) || accountUri.Scheme != Uri.UriSchemeHttps))
        {
            return ValidateOptionsResult.Fail(
                $"Configuration '{BlobStorageOptions.SectionName}:{nameof(BlobStorageOptions.AccountUrl)}' must be a valid HTTPS URI when set.");
        }

        if (string.IsNullOrWhiteSpace(options.ContainerName))
        {
            return ValidateOptionsResult.Fail(
                $"Configuration '{BlobStorageOptions.SectionName}:{nameof(BlobStorageOptions.ContainerName)}' is required when " +
                $"'{BlobStorageOptions.SectionName}:{nameof(BlobStorageOptions.Mode)}' is '{BlobStorageMode.AzureBlob}'.");
        }

        return ValidateOptionsResult.Success;
    }

    private static ValidateOptionsResult ValidateLocalFileSystem(BlobStorageOptions options)
    {
        if (string.IsNullOrWhiteSpace(options.LocalRootPath))
        {
            return ValidateOptionsResult.Fail(
                $"Configuration '{BlobStorageOptions.SectionName}:{nameof(BlobStorageOptions.LocalRootPath)}' is required when " +
                $"'{BlobStorageOptions.SectionName}:{nameof(BlobStorageOptions.Mode)}' is '{BlobStorageMode.LocalFileSystem}'.");
        }

        return ValidateOptionsResult.Success;
    }
}
