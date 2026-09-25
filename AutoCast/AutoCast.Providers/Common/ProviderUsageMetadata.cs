namespace AutoCast.Providers.Common;

/// <summary>
/// Optional usage telemetry captured from a successful provider call, for cost tracking and
/// observability. All members are optional except <see cref="Duration"/>.
/// </summary>
public sealed record ProviderUsageMetadata
{
    /// <summary>The number of input tokens consumed by the call, when reported by the provider.</summary>
    public int? InputTokens { get; init; }

    /// <summary>The number of output tokens produced by the call, when reported by the provider.</summary>
    public int? OutputTokens { get; init; }

    /// <summary>The wall-clock duration of the call.</summary>
    public required TimeSpan Duration { get; init; }

    /// <summary>The model identifier used to serve the call, when applicable.</summary>
    public string? Model { get; init; }
}
