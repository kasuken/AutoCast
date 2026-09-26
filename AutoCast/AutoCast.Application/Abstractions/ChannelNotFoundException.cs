namespace AutoCast.Application.Abstractions;

/// <summary>
/// Thrown when a channel-scoped operation cannot proceed because no channel matching the given
/// identifier is visible to the acting user. This covers both cases identically - no channel with
/// that identifier exists at all, and a channel with that identifier exists but is owned by a
/// different user - and always carries the same generic message (FR-AUTH-02, FR-AUTH-03,
/// TASK-CHANNEL-05). A caller must never be able to tell these two cases apart, since doing so
/// would reveal that a given channel ID exists and belongs to someone else.
/// </summary>
public sealed class ChannelNotFoundException : Exception
{
    /// <summary>
    /// Creates a <see cref="ChannelNotFoundException"/> with the standard, generic message.
    /// </summary>
    public ChannelNotFoundException()
        : base("The channel was not found.")
    {
    }
}
