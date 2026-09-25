using AutoCast.Application.Providers;
using AutoCast.Infrastructure.Configuration;
using Azure;
using Azure.Identity;
using Azure.Security.KeyVault.Secrets;
using Microsoft.Extensions.Options;

namespace AutoCast.Infrastructure.Providers;

/// <summary>
/// <see cref="ISecretResolver"/> implementation backed by Azure Key Vault, authenticating with
/// <see cref="DefaultAzureCredential"/> (managed identity in hosted environments, per NFR-SEC-01).
/// </summary>
public sealed class KeyVaultSecretResolver : ISecretResolver
{
    private readonly SecretClient _secretClient;

    /// <summary>
    /// Creates a <see cref="KeyVaultSecretResolver"/> for the vault configured in <paramref name="options"/>.
    /// </summary>
    /// <param name="options">The Key Vault options; <see cref="KeyVaultOptions.VaultUri"/> must be a valid HTTPS URI.</param>
    public KeyVaultSecretResolver(IOptions<KeyVaultOptions> options)
    {
        ArgumentNullException.ThrowIfNull(options);
        var vaultUri = options.Value.VaultUri;
        ArgumentException.ThrowIfNullOrWhiteSpace(vaultUri);

        _secretClient = new SecretClient(new Uri(vaultUri), new DefaultAzureCredential());
    }

    /// <inheritdoc />
    /// <remarks>
    /// Never logs or otherwise surfaces the resolved secret value; any retrieval failure (missing
    /// secret, transient service error, or authorization failure) is reported as a
    /// <see langword="null"/> result rather than by throwing, so missing secrets fail safely.
    /// </remarks>
    public async Task<string?> TryResolveSecretAsync(string secretName, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(secretName);

        try
        {
            var response = await _secretClient
                .GetSecretAsync(secretName, cancellationToken: cancellationToken)
                .ConfigureAwait(false);
            return response.Value.Value;
        }
        catch (RequestFailedException)
        {
            // Includes 404 (secret not found) and any other Key Vault request failure (throttling,
            // authorization, transient outage): all fail safely as "not resolved" rather than
            // throwing, per FR-PROVIDER-02/NFR-SEC-01.
            return null;
        }
    }
}
