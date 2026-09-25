using AutoCast.Application.Providers;

namespace AutoCast.Infrastructure.Providers;

/// <summary>
/// <see cref="ISecretResolver"/> implementation used when no Key Vault is configured for the
/// current environment (e.g. local development or tests). Always reports secrets as unresolved.
/// </summary>
public sealed class NullSecretResolver : ISecretResolver
{
    /// <inheritdoc />
    public Task<string?> TryResolveSecretAsync(string secretName, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(secretName);
        return Task.FromResult<string?>(null);
    }
}
