using AutoCast.Domain.Enums;

namespace AutoCast.Application.Providers;

/// <summary>
/// The outcome of a readiness check for a single configured provider.
/// </summary>
public sealed record ProviderReadinessResult
{
    /// <summary>The kind of provider this result describes.</summary>
    public required ProviderKind Kind { get; init; }

    /// <summary>The name of the configured provider.</summary>
    public required string ProviderName { get; init; }

    /// <summary>The determined readiness status.</summary>
    public required ProviderReadinessStatus Status { get; init; }

    /// <summary>Actionable, secret-free details explaining the status.</summary>
    public required IReadOnlyList<string> Details { get; init; }

    /// <summary>The UTC timestamp at which this check was performed.</summary>
    public required DateTimeOffset CheckedAtUtc { get; init; }
}
