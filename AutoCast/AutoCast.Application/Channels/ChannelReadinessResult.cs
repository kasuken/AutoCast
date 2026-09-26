namespace AutoCast.Application.Channels;

/// <summary>
/// The outcome of a channel readiness check (TASK-CHANNEL-06): whether automation may start, and
/// if not, every specific, actionable reason it cannot.
/// </summary>
public sealed record ChannelReadinessResult
{
    /// <summary>Whether every prerequisite for starting automated work is satisfied.</summary>
    public required bool IsReady { get; init; }

    /// <summary>
    /// Field-specific, actionable failure messages; empty when <see cref="IsReady"/> is
    /// <see langword="true"/>.
    /// </summary>
    public required IReadOnlyList<string> Failures { get; init; }
}
