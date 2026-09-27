using AutoCast.Providers.Common;

namespace AutoCast.Application.Channels;

/// <summary>
/// Validates that a channel's profile, required provider configurations, and YouTube connection
/// are all in place before automated work (topic generation, scheduling, publishing) may start
/// (TASK-CHANNEL-06, FR-CHANNEL-03).
/// </summary>
public interface IChannelReadinessService
{
    /// <summary>
    /// Checks whether a channel is ready to start automation.
    /// </summary>
    /// <param name="channelId">The channel to check.</param>
    /// <param name="actorUserId">The identifier of the user performing the check; must own the channel.</param>
    /// <param name="options">The timeout and correlation identifier applied to each provider connectivity probe.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <exception cref="AutoCast.Application.Abstractions.ChannelNotFoundException">
    /// The channel does not exist, or <paramref name="actorUserId"/> does not own it - the two
    /// cases are indistinguishable to the caller (TASK-CHANNEL-05).
    /// </exception>
    Task<ChannelReadinessResult> CheckReadinessAsync(
        Guid channelId,
        string actorUserId,
        ProviderCallOptions options,
        CancellationToken cancellationToken);
}
