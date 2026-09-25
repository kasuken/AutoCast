using AutoCast.Domain.Channels;

namespace AutoCast.Application.Abstractions;

/// <summary>
/// A persistence abstraction for loading and saving <see cref="Channel"/> aggregates, allowing
/// application services to remain independent of the concrete persistence technology.
/// </summary>
public interface IChannelRepository
{
    /// <summary>
    /// Finds a channel by its identifier, including the data needed to inspect and mutate its
    /// provider configurations.
    /// </summary>
    /// <param name="channelId">The identifier of the channel to load.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The matching <see cref="Channel"/>, or <see langword="null"/> when none exists.</returns>
    Task<Channel?> FindAsync(Guid channelId, CancellationToken cancellationToken);

    /// <summary>
    /// Finds the single channel owned by a given user, enforcing the single-channel-per-user MVP
    /// limit (FR-CHANNEL-04) as a lookup rather than a scan over all channels.
    /// </summary>
    /// <param name="ownerUserId">The identifier of the owning user.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The owner's <see cref="Channel"/>, or <see langword="null"/> when none exists.</returns>
    Task<Channel?> FindByOwnerAsync(string ownerUserId, CancellationToken cancellationToken);

    /// <summary>
    /// Re-loads a channel from the database, discarding any state this repository's persistence
    /// context previously tracked for it. Intended for retrying an operation after a
    /// <see cref="ConcurrencyConflictException"/>: a plain <see cref="FindAsync"/> on the same
    /// repository/persistence-context instance could otherwise return the same stale, already
    /// tracked aggregate instead of observing the conflicting writer's committed changes.
    /// </summary>
    /// <param name="channelId">The identifier of the channel to reload.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The matching <see cref="Channel"/> with current data, or <see langword="null"/> when none exists.</returns>
    Task<Channel?> ReloadAsync(Guid channelId, CancellationToken cancellationToken);

    /// <summary>
    /// Registers a newly created channel to be inserted on the next <see cref="SaveChangesAsync"/>.
    /// </summary>
    /// <param name="channel">The new channel aggregate to persist.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    Task AddAsync(Channel channel, CancellationToken cancellationToken);

    /// <summary>
    /// Persists any pending changes made to previously loaded aggregates.
    /// </summary>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <exception cref="ConcurrencyConflictException">
    /// Another writer already committed conflicting changes to the same channel since it was loaded.
    /// </exception>
    /// <exception cref="DuplicateChannelOwnerException">
    /// A new channel's owner already owns another channel (FR-CHANNEL-04).
    /// </exception>
    Task SaveChangesAsync(CancellationToken cancellationToken);
}
