using AutoCast.Application.Providers;

namespace AutoCast.Tests.Support.Fakes;

/// <summary>
/// A deterministic, in-memory <see cref="ISecretResolver"/> test double. Secrets are resolved by
/// name from a configured dictionary; any name not configured resolves to <see langword="null"/>,
/// mirroring the "missing secret fails safely" contract without ever touching a real secret store.
/// </summary>
public sealed class FakeSecretResolver : ISecretResolver
{
    private readonly Dictionary<string, string> _secretsByName = new(StringComparer.Ordinal);

    /// <summary>
    /// Configures <paramref name="secretName"/> to resolve to <paramref name="value"/>.
    /// </summary>
    public void ConfigureSecret(string secretName, string value) => _secretsByName[secretName] = value;

    /// <inheritdoc />
    public Task<string?> TryResolveSecretAsync(string secretName, CancellationToken cancellationToken) =>
        Task.FromResult(_secretsByName.TryGetValue(secretName, out var value) ? value : null);
}
