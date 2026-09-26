using AutoCast.Application.Abstractions;
using AutoCast.Domain.Channels;
using AutoCast.Domain.Common;

namespace AutoCast.Application.Planning;

/// <summary>
/// Default <see cref="IProductionSchedulingService"/> implementation, wrapping the already-atomic
/// (within one loaded aggregate) <see cref="Channel.AcceptIdeaAndCreateProduction"/> and
/// <see cref="Channel.ScheduleIdeaAndCreateProduction"/> domain methods with the authorization
/// check and the retry needed to make idempotency hold across two different requests that raced
/// each other from separate loads of the same channel.
/// </summary>
/// <remarks>
/// A losing concurrent request's <see cref="ConcurrencyConflictException"/> is treated as "someone
/// else already committed a conflicting change to this channel" and handled by reloading the
/// channel and retrying once: since the winner's Production is by then present in the reloaded
/// aggregate's <see cref="Channel.Productions"/>, the retried domain call's own duplicate check
/// returns the winner's Production immediately, without mutating anything (see
/// <see cref="Channel.AcceptIdeaAndCreateProduction"/>), so the retried save is a safe no-op.
/// </remarks>
public sealed class ProductionSchedulingService(IChannelRepository channelRepository) : IProductionSchedulingService
{
    private readonly IChannelRepository _channelRepository =
        channelRepository ?? throw new ArgumentNullException(nameof(channelRepository));

    /// <inheritdoc />
    public Task<ProductionSnapshot> AcceptIdeaAsync(
        Guid channelId,
        string actorUserId,
        Guid ideaId,
        DateTimeOffset nowUtc,
        CancellationToken cancellationToken) =>
        ExecuteWithConflictRetryAsync(
            channelId,
            actorUserId,
            channel => channel.AcceptIdeaAndCreateProduction(ideaId, nowUtc),
            cancellationToken);

    /// <inheritdoc />
    public Task<ProductionSnapshot> ScheduleIdeaAsync(
        Guid channelId,
        string actorUserId,
        Guid ideaId,
        DateOnly localDate,
        TimeOnly localTime,
        TimeZoneId timeZoneId,
        string rescheduleReason,
        DateTimeOffset nowUtc,
        CancellationToken cancellationToken) =>
        ExecuteWithConflictRetryAsync(
            channelId,
            actorUserId,
            channel =>
            {
                var scheduledAtUtc = timeZoneId.ToUtcInstant(localDate, localTime);
                var (_, production) = channel.ScheduleIdeaAndCreateProduction(
                    ideaId, scheduledAtUtc, timeZoneId, actorUserId, rescheduleReason, nowUtc);
                return production;
            },
            cancellationToken);

    private async Task<ProductionSnapshot> ExecuteWithConflictRetryAsync(
        Guid channelId,
        string actorUserId,
        Func<Channel, Domain.Productions.Production> operation,
        CancellationToken cancellationToken)
    {
        var channel = await LoadAuthorizedChannelAsync(channelId, actorUserId, cancellationToken).ConfigureAwait(false);
        try
        {
            var production = operation(channel);
            await _channelRepository.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            return ProductionSnapshot.FromProduction(production);
        }
        catch (ConcurrencyConflictException)
        {
            // A plain reload (FindAsync) on this same repository/DbContext instance would return
            // the identity map's already-tracked, stale Channel rather than the winner's committed
            // changes, so ReloadAsync explicitly discards tracked state first.
            var reloadedChannel = await _channelRepository.ReloadAsync(channelId, cancellationToken).ConfigureAwait(false);
            if (reloadedChannel is null)
            {
                throw new InvalidOperationException("The channel was not found.");
            }

            if (!string.Equals(reloadedChannel.OwnerUserId, actorUserId, StringComparison.Ordinal))
            {
                throw new UnauthorizedAccessException("The actor is not authorized to access this channel.");
            }

            var production = operation(reloadedChannel);
            await _channelRepository.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            return ProductionSnapshot.FromProduction(production);
        }
    }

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
