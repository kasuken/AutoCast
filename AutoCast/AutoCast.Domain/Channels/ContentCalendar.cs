using AutoCast.Domain.Common;

namespace AutoCast.Domain.Channels;

public sealed class ContentCalendar
{
    private ContentCalendar()
    {
    }

    internal ContentCalendar(Guid channelId, TimeZoneId defaultTimeZoneId)
    {
        Id = Guid.NewGuid();
        ChannelId = channelId;
        DefaultTimeZoneId = TimeZoneId.From(defaultTimeZoneId.Value);
    }

    public Guid Id { get; private set; }
    public Guid ChannelId { get; private set; }
    public TimeZoneId DefaultTimeZoneId { get; private set; }

    private List<CalendarSlot> SlotEntries { get; set; } = [];

    public IReadOnlyCollection<CalendarSlot> Slots => SlotEntries.AsReadOnly();

    internal CalendarSlot ScheduleIdea(
        ContentIdea idea,
        DateTimeOffset scheduledAtUtc,
        TimeZoneId timeZoneId,
        DateTimeOffset createdAtUtc)
    {
        ArgumentNullException.ThrowIfNull(idea);
        if (idea.ChannelId != ChannelId)
        {
            throw new DomainRuleViolationException("A calendar cannot schedule an idea owned by another channel.");
        }

        if (SlotEntries.Any(slot => slot.ContentIdeaId == idea.Id))
        {
            throw new DomainRuleViolationException("An idea can be assigned to only one calendar slot.");
        }

        var schedule = DomainGuard.Utc(scheduledAtUtc, nameof(scheduledAtUtc));
        if (SlotEntries.Any(slot =>
                slot.Status == Enums.CalendarSlotStatus.Planned &&
                slot.ScheduledAtUtc == schedule))
        {
            throw new DomainRuleViolationException("A planned calendar slot already exists at that time.");
        }

        idea.Schedule(createdAtUtc);
        var slot = new CalendarSlot(ChannelId, Id, schedule, timeZoneId, idea, createdAtUtc);
        SlotEntries.Add(slot);
        return slot;
    }

    internal CalendarSlot AddPlaceholderSlot(DateTimeOffset scheduledAtUtc, DateTimeOffset createdAtUtc)
    {
        var schedule = DomainGuard.Utc(scheduledAtUtc, nameof(scheduledAtUtc));
        if (SlotEntries.Any(slot =>
                slot.Status == Enums.CalendarSlotStatus.Planned &&
                slot.ScheduledAtUtc == schedule))
        {
            throw new DomainRuleViolationException("A planned calendar slot already exists at that time.");
        }

        var slot = new CalendarSlot(ChannelId, Id, schedule, DefaultTimeZoneId, null, createdAtUtc);
        SlotEntries.Add(slot);
        return slot;
    }

    internal CalendarSlot GetSlot(Guid slotId) =>
        SlotEntries.SingleOrDefault(slot => slot.Id == slotId)
        ?? throw new DomainRuleViolationException("The calendar slot does not belong to this calendar.");

    internal CalendarSlot? FindSlotForIdea(Guid ideaId) =>
        SlotEntries.SingleOrDefault(slot => slot.ContentIdeaId == ideaId);

    internal void RescheduleSlot(
        Guid slotId,
        DateTimeOffset scheduledAtUtc,
        TimeZoneId timeZoneId,
        string changedByUserId,
        string reason,
        DateTimeOffset changedAtUtc)
    {
        var slot = GetSlot(slotId);
        var schedule = DomainGuard.Utc(scheduledAtUtc, nameof(scheduledAtUtc));
        if (SlotEntries.Any(other =>
                other.Id != slotId &&
                other.Status == Enums.CalendarSlotStatus.Planned &&
                other.ScheduledAtUtc == schedule))
        {
            throw new DomainRuleViolationException("A planned calendar slot already exists at that time.");
        }

        slot.Reschedule(schedule, timeZoneId, changedByUserId, reason, changedAtUtc);
    }

    internal void UpdateDefaultTimeZone(TimeZoneId timeZoneId)
    {
        DefaultTimeZoneId = TimeZoneId.From(timeZoneId.Value);
    }
}
