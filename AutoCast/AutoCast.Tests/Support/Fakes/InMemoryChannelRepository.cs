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
    private readonly List<Channel> _pendingAdds = [];
    private readonly Lock _lock = new();

    /// <summary>
    /// Adds or replaces the channel stored under its own <see cref="Channel.Id"/>, bypassing the
    /// duplicate-owner check performed by <see cref="AddAsync"/>/<see cref="SaveChangesAsync"/>.
    /// Intended for test fixture setup, not for exercising <c>ChannelService.CreateAsync</c>.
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
    public Task<Channel?> ReloadAsync(Guid channelId, CancellationToken cancellationToken) =>
        FindAsync(channelId, cancellationToken);

    /// <inheritdoc />
    public Task<Channel?> FindAnyAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(_channels.Values.FirstOrDefault());
    }

    /// <inheritdoc />
    public Task<Channel?> FindByOwnerAsync(string ownerUserId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentException.ThrowIfNullOrWhiteSpace(ownerUserId);
        return Task.FromResult(_channels.Values.SingleOrDefault(
            channel => string.Equals(channel.OwnerUserId, ownerUserId, StringComparison.Ordinal)));
    }

    /// <inheritdoc />
    public Task AddAsync(Channel channel, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(channel);
        cancellationToken.ThrowIfCancellationRequested();
        lock (_lock)
        {
            _pendingAdds.Add(channel);
        }

        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task SaveChangesAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_lock)
        {
            // Mirrors the database's unique-owner constraint, evaluated at commit time (not at
            // AddAsync time) so two racing creations for the same owner - both of which observed
            // no existing channel via FindByOwnerAsync - can be exercised deterministically: only
            // the first SaveChangesAsync call commits, the second throws.
            foreach (var pending in _pendingAdds)
            {
                if (_channels.Values.Any(existing =>
                        string.Equals(existing.OwnerUserId, pending.OwnerUserId, StringComparison.Ordinal)))
                {
                    _pendingAdds.Remove(pending);
                    throw new DuplicateChannelOwnerException(
                        "This user already owns a channel; only one channel per user is supported.");
                }

                _channels[pending.Id] = pending;
            }

            _pendingAdds.Clear();
        }

        return Task.CompletedTask;
    }
}
