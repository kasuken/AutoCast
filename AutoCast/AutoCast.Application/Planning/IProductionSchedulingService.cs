using AutoCast.Domain.Common;

namespace AutoCast.Application.Planning;

/// <summary>
/// Atomically links an accepted or scheduled content idea to exactly one <c>Production</c>
/// (TASK-PLAN-05, FR-PLAN-05), tolerating repeated/concurrent requests for the same idea.
/// </summary>
public interface IProductionSchedulingService
{
    /// <summary>
    /// Accepts a content idea and creates its Production, or returns the existing Production if
    /// this idea was already accepted/scheduled - including when a concurrent duplicate request
    /// raced this one.
    /// </summary>
    /// <param name="channelId">The channel that owns the idea.</param>
    /// <param name="actorUserId">The identifier of the user performing the change; must own the channel.</param>
    /// <param name="ideaId">The idea to accept.</param>
    /// <param name="nowUtc">The current UTC instant.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <exception cref="InvalidOperationException">The channel does not exist.</exception>
    /// <exception cref="UnauthorizedAccessException"><paramref name="actorUserId"/> does not own the channel.</exception>
    Task<ProductionSnapshot> AcceptIdeaAsync(
        Guid channelId,
        string actorUserId,
        Guid ideaId,
        DateTimeOffset nowUtc,
        CancellationToken cancellationToken);

    /// <summary>
    /// Schedules a content idea onto a calendar slot at a local date/time and creates its
    /// Production, or returns the existing Production if this idea was already
    /// accepted/scheduled - including when a concurrent duplicate request raced this one.
    /// </summary>
    /// <param name="channelId">The channel that owns the idea.</param>
    /// <param name="actorUserId">The identifier of the user performing the change; must own the channel.</param>
    /// <param name="ideaId">The idea to schedule.</param>
    /// <param name="localDate">The local calendar date to schedule the idea onto.</param>
    /// <param name="localTime">The local wall-clock time to schedule the idea onto.</param>
    /// <param name="timeZoneId">The time zone the local date/time is expressed in.</param>
    /// <param name="rescheduleReason">A human-readable reason, used only if an existing slot for this idea is moved.</param>
    /// <param name="nowUtc">The current UTC instant.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <exception cref="InvalidOperationException">The channel does not exist.</exception>
    /// <exception cref="UnauthorizedAccessException"><paramref name="actorUserId"/> does not own the channel.</exception>
    Task<ProductionSnapshot> ScheduleIdeaAsync(
        Guid channelId,
        string actorUserId,
        Guid ideaId,
        DateOnly localDate,
        TimeOnly localTime,
        TimeZoneId timeZoneId,
        string rescheduleReason,
        DateTimeOffset nowUtc,
        CancellationToken cancellationToken);
}
