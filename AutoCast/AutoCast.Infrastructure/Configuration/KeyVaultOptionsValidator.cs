using Microsoft.Extensions.Options;

namespace AutoCast.Infrastructure.Configuration;

internal sealed class KeyVaultOptionsValidator : IValidateOptions<KeyVaultOptions>
{
    public ValidateOptionsResult Validate(string? name, KeyVaultOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        if (string.IsNullOrWhiteSpace(options.VaultUri))
        {
            // Key Vault is optional: an unset URI means secret resolution falls back to
            // NullSecretResolver rather than failing startup.
            return ValidateOptionsResult.Success;
        }

        if (!Uri.TryCreate(options.VaultUri, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps)
        {
            return ValidateOptionsResult.Fail(
                $"Configuration '{KeyVaultOptions.VaultUriConfigurationKey}' must be a valid HTTPS URI when set.");
        }

        return ValidateOptionsResult.Success;
    }
}
