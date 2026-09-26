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
    /// Field-specific, actionable failures, one per unmet readiness rule; empty when
    /// <see cref="IsReady"/> is <see langword="true"/>.
    /// </summary>
    public required IReadOnlyList<ChannelReadinessFailure> Failures { get; init; }
}

/// <summary>
/// One unmet readiness rule (TASK-CHANNEL-06): a stable, named dimension (e.g.
/// <c>"Provider:LanguageModel"</c>, <c>"YouTubeConnection"</c>) that code can branch or test on,
/// paired with the human-readable, actionable message shown to the user. New rules/dimensions are
/// added by extending <see cref="ChannelReadinessService"/>'s rule set, not by changing this shape.
/// </summary>
public sealed record ChannelReadinessFailure
{
    /// <summary>The stable identifier of the readiness rule that failed.</summary>
    public required string Rule { get; init; }

    /// <summary>The human-readable, actionable failure message.</summary>
    public required string Message { get; init; }

    /// <inheritdoc />
    /// <remarks>Returns <see cref="Message"/> so existing "just print each failure" call sites keep working unchanged.</remarks>
    public override string ToString() => Message;
}
