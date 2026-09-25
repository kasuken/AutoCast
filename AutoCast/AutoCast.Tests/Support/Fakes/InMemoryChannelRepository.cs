using System.Collections.Concurrent;
using AutoCast.Application.Abstractions;
using AutoCast.Domain.Channels;

namespace AutoCast.Tests.Support.Fakes;

/// <summary>
/// An in-memory <see cref="IChannelRepository"/> test double backed by a dictionary, used to
/// exercise application-layer services without a real database.
/// </summary>
public sealed class InMemoryChannelRepository : IChannelRepository
{
    private readonly ConcurrentDictionary<Guid, Channel> _channels = new();

    /// <summary>
    /// Adds or replaces the channel stored under its own <see cref="Channel.Id"/>.
    /// </summary>
    /// <param name="channel">The channel to seed the repository with.</param>
    public void Seed(Channel channel)
    {
        ArgumentNullException.ThrowIfNull(channel);
        _channels[channel.Id] = channel;
    }

    /// <inheritdoc />
    public Task<Channel?> FindAsync(Guid channelId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(_channels.GetValueOrDefault(channelId));
    }

    /// <inheritdoc />
    public Task SaveChangesAsync(CancellationToken cancellationToken)
    {
        // Mutations happen in-place on the tracked aggregate instances, so there is nothing
        // additional to persist; this only honors cancellation for interface conformance.
        cancellationToken.ThrowIfCancellationRequested();
        return Task.CompletedTask;
    }
}
