using AutoCast.Application.Abstractions;
using AutoCast.Domain.Channels;
using AutoCast.Domain.Common;

namespace AutoCast.Application.Planning;

/// <summary>
/// Default <see cref="IContentCalendarService"/> implementation backed by
/// <see cref="IChannelRepository"/> and the <see cref="Channel"/> aggregate's calendar mutators.
/// </summary>
public sealed class ContentCalendarService(IChannelRepository channelRepository) : IContentCalendarService
{
    private readonly IChannelRepository _channelRepository =
        channelRepository ?? throw new ArgumentNullException(nameof(channelRepository));

    /// <inheritdoc />
    public async Task<IReadOnlyList<CalendarSlotSnapshot>> GetSlotsAsync(
        Guid channelId,
        string actorUserId,
        DateTimeOffset rangeStartUtc,
        DateTimeOffset rangeEndUtc,
        CancellationToken cancellationToken)
    {
        var channel = await LoadAuthorizedChannelAsync(channelId, actorUserId, cancellationToken).ConfigureAwait(false);
        return channel.Calendar.Slots
            .Where(slot => slot.ScheduledAtUtc >= rangeStartUtc && slot.ScheduledAtUtc < rangeEndUtc)
            .OrderBy(slot => slot.ScheduledAtUtc)
            .Select(CalendarSlotSnapshot.FromSlot)
            .ToArray();
    }

    /// <inheritdoc />
    public async Task<CalendarSlotSnapshot> ScheduleSlotAsync(
        Guid channelId,
        string actorUserId,
        DateOnly localDate,
        TimeOnly localTime,
        TimeZoneId timeZoneId,
        DateTimeOffset nowUtc,
        CancellationToken cancellationToken)
    {
        var channel = await LoadAuthorizedChannelAsync(channelId, actorUserId, cancellationToken).ConfigureAwait(false);
        var scheduledAtUtc = timeZoneId.ToUtcInstant(localDate, localTime);
        var slot = channel.AddCalendarSlot(scheduledAtUtc, nowUtc);
        await _channelRepository.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return CalendarSlotSnapshot.FromSlot(slot);
    }

    /// <inheritdoc />
    public async Task<CalendarSlotSnapshot> MoveSlotAsync(
        Guid channelId,
        string actorUserId,
        Guid slotId,
        DateOnly localDate,
        TimeOnly localTime,
        TimeZoneId timeZoneId,
        string reason,
        DateTimeOffset nowUtc,
        CancellationToken cancellationToken)
    {
        var channel = await LoadAuthorizedChannelAsync(channelId, actorUserId, cancellationToken).ConfigureAwait(false);
        var scheduledAtUtc = timeZoneId.ToUtcInstant(localDate, localTime);
        channel.RescheduleCalendarSlot(slotId, scheduledAtUtc, timeZoneId, actorUserId, reason, nowUtc);
        await _channelRepository.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        var slot = channel.Calendar.Slots.Single(candidate => candidate.Id == slotId);
        return CalendarSlotSnapshot.FromSlot(slot);
    }

    /// <inheritdoc />
    public async Task CancelSlotAsync(
        Guid channelId,
        string actorUserId,
        Guid slotId,
        DateTimeOffset nowUtc,
        CancellationToken cancellationToken)
    {
        var channel = await LoadAuthorizedChannelAsync(channelId, actorUserId, cancellationToken).ConfigureAwait(false);
        channel.CancelCalendarSlot(slotId, nowUtc);
        await _channelRepository.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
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
