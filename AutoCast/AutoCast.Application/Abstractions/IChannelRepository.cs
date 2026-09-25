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
    /// Persists any pending changes made to previously loaded aggregates.
    /// </summary>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    Task SaveChangesAsync(CancellationToken cancellationToken);
}
