using AutoCast.Domain.Common;

namespace AutoCast.Application.Planning;

/// <summary>
/// Manages an authenticated channel's editorial calendar slots (TASK-PLAN-01), resolving local
/// wall-clock date/time inputs to DST-safe UTC instants before persisting them.
/// </summary>
public interface IContentCalendarService
{
    /// <summary>
    /// Retrieves the calendar slots scheduled within a UTC time range.
    /// </summary>
    /// <param name="channelId">The channel whose calendar to read.</param>
    /// <param name="actorUserId">The identifier of the user performing the read; must own the channel.</param>
    /// <param name="rangeStartUtc">The inclusive start of the range.</param>
    /// <param name="rangeEndUtc">The exclusive end of the range.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    Task<IReadOnlyList<CalendarSlotSnapshot>> GetSlotsAsync(
        Guid channelId,
        string actorUserId,
        DateTimeOffset rangeStartUtc,
        DateTimeOffset rangeEndUtc,
        CancellationToken cancellationToken);

    /// <summary>
    /// Schedules a new placeholder calendar slot (no idea attached yet) at a local date/time.
    /// </summary>
    /// <param name="channelId">The channel to schedule the slot for.</param>
    /// <param name="actorUserId">The identifier of the user performing the change; must own the channel.</param>
    /// <param name="localDate">The local calendar date for the slot.</param>
    /// <param name="localTime">The local wall-clock time for the slot.</param>
    /// <param name="timeZoneId">The time zone the local date/time is expressed in.</param>
    /// <param name="nowUtc">The current UTC instant.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <exception cref="DomainRuleViolationException">
    /// A planned slot already exists at the resolved UTC instant.
    /// </exception>
    Task<CalendarSlotSnapshot> ScheduleSlotAsync(
        Guid channelId,
        string actorUserId,
        DateOnly localDate,
        TimeOnly localTime,
        TimeZoneId timeZoneId,
        DateTimeOffset nowUtc,
        CancellationToken cancellationToken);

    /// <summary>
    /// Moves an existing planned calendar slot to a new local date/time, recording an audit entry.
    /// </summary>
    /// <param name="channelId">The channel that owns the slot.</param>
    /// <param name="actorUserId">The identifier of the user performing the change; must own the channel.</param>
    /// <param name="slotId">The slot to move.</param>
    /// <param name="localDate">The new local calendar date.</param>
    /// <param name="localTime">The new local wall-clock time.</param>
    /// <param name="timeZoneId">The time zone the local date/time is expressed in.</param>
    /// <param name="reason">A human-readable reason for the move.</param>
    /// <param name="nowUtc">The current UTC instant.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <exception cref="DomainRuleViolationException">
    /// A planned slot already exists at the resolved UTC instant, or the slot is not planned.
    /// </exception>
    Task<CalendarSlotSnapshot> MoveSlotAsync(
        Guid channelId,
        string actorUserId,
        Guid slotId,
        DateOnly localDate,
        TimeOnly localTime,
        TimeZoneId timeZoneId,
        string reason,
        DateTimeOffset nowUtc,
        CancellationToken cancellationToken);

    /// <summary>
    /// Cancels a planned calendar slot.
    /// </summary>
    /// <param name="channelId">The channel that owns the slot.</param>
    /// <param name="actorUserId">The identifier of the user performing the change; must own the channel.</param>
    /// <param name="slotId">The slot to cancel.</param>
    /// <param name="nowUtc">The current UTC instant.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    Task CancelSlotAsync(
        Guid channelId,
        string actorUserId,
        Guid slotId,
        DateTimeOffset nowUtc,
        CancellationToken cancellationToken);
}
