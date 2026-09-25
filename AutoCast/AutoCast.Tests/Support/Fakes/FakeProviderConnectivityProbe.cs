using AutoCast.Domain.Enums;
using AutoCast.Providers.Common;

namespace AutoCast.Tests.Support.Fakes;

/// <summary>
/// A deterministic, network-free <see cref="IProviderConnectivityProbe"/> test double whose
/// <see cref="Kind"/> and outcome are fully configurable, used to exercise
/// <c>ProviderReadinessService</c> paths without real provider connectivity.
/// </summary>
public sealed class FakeProviderConnectivityProbe : IProviderConnectivityProbe
{
    private const string ProviderName = "FakeProviderConnectivityProbe";

    /// <summary>
    /// Creates a probe reporting readiness for <paramref name="kind"/>.
    /// </summary>
    /// <param name="kind">The provider kind this probe checks connectivity for.</param>
    public FakeProviderConnectivityProbe(ProviderKind kind)
    {
        Kind = kind;
    }

    /// <inheritdoc />
    public ProviderKind Kind { get; }

    /// <summary>The behavior applied by <see cref="CheckAsync"/>.</summary>
    public FakeProviderBehavior Behavior { get; } = new();

    /// <inheritdoc />
    public Task<ProviderOutcome<bool>> CheckAsync(ProviderCallOptions options, CancellationToken cancellationToken) =>
        FakeProviderExecutor.ExecuteAsync(
            Behavior,
            ProviderName,
            options,
            _ => Task.FromResult(true),
            cancellationToken);
}
