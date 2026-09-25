namespace AutoCast.Application.Providers;

/// <summary>
/// Resolves secret values from a secret store (e.g. Azure Key Vault) by name, without ever
/// exposing the resolution mechanism to callers.
/// </summary>
/// <remarks>
/// Implementations must never throw when a secret cannot be found; a missing or inaccessible
/// secret must fail safely by returning <see langword="null"/> (FR-PROVIDER-02, NFR-SEC-01).
/// Implementations must also never log the resolved secret value.
/// </remarks>
public interface ISecretResolver
{
    /// <summary>
    /// Attempts to resolve the current value of a named secret.
    /// </summary>
    /// <param name="secretName">The name of the secret in the backing secret store.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// The resolved secret value, or <see langword="null"/> when the secret does not exist or
    /// cannot be retrieved. Never throws for a "not found" or transient retrieval failure.
    /// </returns>
    Task<string?> TryResolveSecretAsync(string secretName, CancellationToken cancellationToken);
}
