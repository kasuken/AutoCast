using AutoCast.Domain.Common;
using AutoCast.Domain.Enums;

namespace AutoCast.Domain.Channels;

public sealed class CalendarSlot
{
    private CalendarSlot()
    {
        Idea = null!;
    }

    internal CalendarSlot(
        Guid channelId,
        Guid calendarId,
        DateTimeOffset scheduledAtUtc,
        TimeZoneId timeZoneId,
        ContentIdea? idea,
        DateTimeOffset createdAtUtc)
    {
        Id = Guid.NewGuid();
        ChannelId = channelId;
        CalendarId = calendarId;
        ScheduledAtUtc = DomainGuard.Utc(scheduledAtUtc, nameof(scheduledAtUtc));
        TimeZoneId = TimeZoneId.From(timeZoneId.Value);
        Idea = idea;
        ContentIdeaId = idea?.Id;
        CreatedAtUtc = DomainGuard.Utc(createdAtUtc, nameof(createdAtUtc));
        Status = CalendarSlotStatus.Planned;
    }

    public Guid Id { get; private set; }
    public Guid ChannelId { get; private set; }
    public Guid CalendarId { get; private set; }
    public Guid? ContentIdeaId { get; private set; }
    public ContentIdea? Idea { get; private set; }
    public DateTimeOffset ScheduledAtUtc { get; private set; }
    public TimeZoneId TimeZoneId { get; private set; }
    public CalendarSlotStatus Status { get; private set; }
    public DateTimeOffset CreatedAtUtc { get; private set; }

    private List<CalendarReschedule> RescheduleEntries { get; set; } = [];

    public IReadOnlyCollection<CalendarReschedule> RescheduleHistory => RescheduleEntries.AsReadOnly();

    internal void Reschedule(
        DateTimeOffset scheduledAtUtc,
        TimeZoneId timeZoneId,
        string changedByUserId,
        string reason,
        DateTimeOffset changedAtUtc)
    {
        if (Status != CalendarSlotStatus.Planned)
        {
            throw new DomainRuleViolationException("Only planned calendar slots can be rescheduled.");
        }

        var newSchedule = DomainGuard.Utc(scheduledAtUtc, nameof(scheduledAtUtc));
        var newTimeZone = TimeZoneId.From(timeZoneId.Value);
        if (newSchedule == ScheduledAtUtc && newTimeZone == TimeZoneId)
        {
            return;
        }

        var changedAt = DomainGuard.Utc(changedAtUtc, nameof(changedAtUtc));
        if (changedAt < CreatedAtUtc ||
            (RescheduleEntries.Count > 0 && changedAt < RescheduleEntries[^1].ChangedAtUtc))
        {
            throw new ArgumentException("The change timestamp cannot precede the slot history.", nameof(changedAtUtc));
        }

        RescheduleEntries.Add(new CalendarReschedule(
            ScheduledAtUtc,
            TimeZoneId,
            newSchedule,
            newTimeZone,
            changedByUserId,
            reason,
            changedAt));
        ScheduledAtUtc = newSchedule;
        TimeZoneId = newTimeZone;
    }

    internal void Cancel()
    {
        if (Status != CalendarSlotStatus.Planned)
        {
            throw new DomainRuleViolationException("Only planned calendar slots can be cancelled.");
        }

        Status = CalendarSlotStatus.Cancelled;
    }

    internal void Complete()
    {
        if (Status != CalendarSlotStatus.Planned)
        {
            throw new DomainRuleViolationException("Only planned calendar slots can be completed.");
        }

        Status = CalendarSlotStatus.Completed;
    }
}
