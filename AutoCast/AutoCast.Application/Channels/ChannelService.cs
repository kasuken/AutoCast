using AutoCast.Application.Abstractions;
using AutoCast.Domain.Channels;

namespace AutoCast.Application.Channels;

/// <summary>
/// Default <see cref="IChannelService"/> implementation backed by <see cref="IChannelRepository"/>.
/// </summary>
public sealed class ChannelService(IChannelRepository channelRepository) : IChannelService
{
    private readonly IChannelRepository _channelRepository =
        channelRepository ?? throw new ArgumentNullException(nameof(channelRepository));

    /// <inheritdoc />
    public async Task<ChannelSnapshot?> GetForOwnerAsync(string ownerUserId, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(ownerUserId);
        var channel = await _channelRepository.FindByOwnerAsync(ownerUserId, cancellationToken).ConfigureAwait(false);
        return channel is null ? null : ChannelSnapshot.FromChannel(channel);
    }

    /// <inheritdoc />
    public async Task<ChannelSnapshot> CreateAsync(
        string ownerUserId,
        ChannelProfileSettings profileSettings,
        ChannelStrategySettings strategySettings,
        DateTimeOffset nowUtc,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(ownerUserId);

        // A fast, friendly pre-check: the authoritative enforcement is still the database's unique
        // index on OwnerUserId, translated to the same DuplicateChannelOwnerException by
        // IChannelRepository.SaveChangesAsync when a concurrent request wins the race.
        var existing = await _channelRepository.FindByOwnerAsync(ownerUserId, cancellationToken).ConfigureAwait(false);
        if (existing is not null)
        {
            throw new DuplicateChannelOwnerException(
                "This user already owns a channel; only one channel per user is supported.");
        }

        var channel = Channel.Create(ownerUserId, profileSettings, strategySettings, nowUtc);
        await _channelRepository.AddAsync(channel, cancellationToken).ConfigureAwait(false);
        await _channelRepository.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return ChannelSnapshot.FromChannel(channel);
    }

    /// <inheritdoc />
    public async Task<ChannelSnapshot> UpdateProfileAsync(
        Guid channelId,
        string actorUserId,
        ChannelProfileSettings profileSettings,
        DateTimeOffset nowUtc,
        CancellationToken cancellationToken)
    {
        var channel = await LoadAuthorizedChannelAsync(channelId, actorUserId, cancellationToken).ConfigureAwait(false);
        channel.UpdateProfile(profileSettings, nowUtc);
        await _channelRepository.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return ChannelSnapshot.FromChannel(channel);
    }

    /// <inheritdoc />
    public async Task<ChannelSnapshot> UpdateStrategyAsync(
        Guid channelId,
        string actorUserId,
        ChannelStrategySettings strategySettings,
        DateTimeOffset nowUtc,
        CancellationToken cancellationToken)
    {
        var channel = await LoadAuthorizedChannelAsync(channelId, actorUserId, cancellationToken).ConfigureAwait(false);
        channel.UpdateStrategy(strategySettings, nowUtc);
        await _channelRepository.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return ChannelSnapshot.FromChannel(channel);
    }

    /// <summary>
    /// Loads a channel and verifies that <paramref name="actorUserId"/> owns it, without leaking
    /// whether a channel owned by a different user exists.
    /// </summary>
    private async Task<Channel> LoadAuthorizedChannelAsync(
        Guid channelId,
        string actorUserId,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(actorUserId);

        var channel = await _channelRepository.FindAsync(channelId, cancellationToken).ConfigureAwait(false);
        if (channel is null)
        {
            throw new InvalidOperationException("The channel was not found.");
        }

        if (!string.Equals(channel.OwnerUserId, actorUserId, StringComparison.Ordinal))
        {
            throw new UnauthorizedAccessException("The actor is not authorized to access this channel.");
        }

        return channel;
    }
}
