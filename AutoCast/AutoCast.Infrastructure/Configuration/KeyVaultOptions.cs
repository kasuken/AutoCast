namespace AutoCast.Infrastructure.Configuration;

/// <summary>
/// Configuration for the Azure Key Vault used to resolve provider secret references.
/// </summary>
/// <remarks>
/// Key Vault is optional: environments without a configured vault (e.g. local development or
/// tests) fall back to <see cref="AutoCast.Infrastructure.Providers.NullSecretResolver"/> so that
/// missing secrets fail safely instead of the application failing to start.
/// </remarks>
public sealed class KeyVaultOptions
{
    /// <summary>
    /// Gets the fully-qualified configuration key for the Key Vault URI.
    /// </summary>
    public const string VaultUriConfigurationKey = "KeyVault:VaultUri";

    /// <summary>
    /// Gets or sets the URI of the Azure Key Vault instance (e.g. "https://my-vault.vault.azure.net/").
    /// A <see langword="null"/> or empty value means Key Vault is not configured for this environment.
    /// </summary>
    public string? VaultUri { get; set; }
}
