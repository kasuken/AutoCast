using AutoCast.Application.Abstractions;
using AutoCast.Domain.Channels;

namespace AutoCast.Application.Channels;

/// <summary>
/// Application service for creating and editing a user's channel profile and editorial strategy
/// (TASK-CHANNEL-01, TASK-CHANNEL-02, TASK-CHANNEL-05).
/// </summary>
public interface IChannelService
{
    /// <summary>
    /// Finds the channel owned by <paramref name="ownerUserId"/>, if one exists.
    /// </summary>
    /// <param name="ownerUserId">The identifier of the owning user.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The owner's channel snapshot, or <see langword="null"/> when none exists yet.</returns>
    Task<ChannelSnapshot?> GetForOwnerAsync(string ownerUserId, CancellationToken cancellationToken);

    /// <summary>
    /// Creates the single channel owned by <paramref name="ownerUserId"/>.
    /// </summary>
    /// <param name="ownerUserId">The identifier of the owning user.</param>
    /// <param name="profileSettings">The initial channel profile.</param>
    /// <param name="strategySettings">The initial editorial strategy.</param>
    /// <param name="nowUtc">The current UTC instant.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <exception cref="DuplicateChannelOwnerException">
    /// <paramref name="ownerUserId"/> already owns a channel (FR-CHANNEL-04), including when a
    /// concurrent creation request commits first.
    /// </exception>
    Task<ChannelSnapshot> CreateAsync(
        string ownerUserId,
        ChannelProfileSettings profileSettings,
        ChannelStrategySettings strategySettings,
        DateTimeOffset nowUtc,
        CancellationToken cancellationToken);

    /// <summary>
    /// Updates the channel profile (FR-CHANNEL-01).
    /// </summary>
    /// <param name="channelId">The channel to update.</param>
    /// <param name="actorUserId">The identifier of the acting user; must own the channel.</param>
    /// <param name="profileSettings">The new profile settings.</param>
    /// <param name="nowUtc">The current UTC instant.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <exception cref="ChannelNotFoundException">
    /// The channel does not exist, or <paramref name="actorUserId"/> does not own it - the two
    /// cases are indistinguishable to the caller (TASK-CHANNEL-05).
    /// </exception>
    Task<ChannelSnapshot> UpdateProfileAsync(
        Guid channelId,
        string actorUserId,
        ChannelProfileSettings profileSettings,
        DateTimeOffset nowUtc,
        CancellationToken cancellationToken);

    /// <summary>
    /// Updates the channel's editorial strategy (FR-CHANNEL-02).
    /// </summary>
    /// <param name="channelId">The channel to update.</param>
    /// <param name="actorUserId">The identifier of the acting user; must own the channel.</param>
    /// <param name="strategySettings">The new strategy settings.</param>
    /// <param name="nowUtc">The current UTC instant.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <exception cref="ChannelNotFoundException">
    /// The channel does not exist, or <paramref name="actorUserId"/> does not own it - the two
    /// cases are indistinguishable to the caller (TASK-CHANNEL-05).
    /// </exception>
    Task<ChannelSnapshot> UpdateStrategyAsync(
        Guid channelId,
        string actorUserId,
        ChannelStrategySettings strategySettings,
        DateTimeOffset nowUtc,
        CancellationToken cancellationToken);
}
