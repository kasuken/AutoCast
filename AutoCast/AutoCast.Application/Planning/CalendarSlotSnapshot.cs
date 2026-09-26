using AutoCast.Domain.Channels;
using AutoCast.Domain.Enums;

namespace AutoCast.Application.Planning;

/// <summary>
/// A read-only, serialization-safe projection of a <see cref="CalendarSlot"/>.
/// </summary>
public sealed record CalendarSlotSnapshot
{
    public required Guid Id { get; init; }
    public required DateTimeOffset ScheduledAtUtc { get; init; }
    public required string TimeZoneId { get; init; }
    public required CalendarSlotStatus Status { get; init; }
    public required Guid? ContentIdeaId { get; init; }

    internal static CalendarSlotSnapshot FromSlot(CalendarSlot slot) => new()
    {
        Id = slot.Id,
        ScheduledAtUtc = slot.ScheduledAtUtc,
        TimeZoneId = slot.TimeZoneId.Value,
        Status = slot.Status,
        ContentIdeaId = slot.ContentIdeaId
    };
}
