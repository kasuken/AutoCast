using AutoCast.Domain.Common;

namespace AutoCast.Domain.Channels;

public sealed class CalendarReschedule
{
    private CalendarReschedule()
    {
        ChangedByUserId = null!;
        Reason = null!;
    }

    internal CalendarReschedule(
        DateTimeOffset previousScheduledAtUtc,
        TimeZoneId previousTimeZoneId,
        DateTimeOffset scheduledAtUtc,
        TimeZoneId timeZoneId,
        string changedByUserId,
        string reason,
        DateTimeOffset changedAtUtc)
    {
        Id = Guid.NewGuid();
        PreviousScheduledAtUtc = DomainGuard.Utc(previousScheduledAtUtc, nameof(previousScheduledAtUtc));
        PreviousTimeZoneId = TimeZoneId.From(previousTimeZoneId.Value);
        ScheduledAtUtc = DomainGuard.Utc(scheduledAtUtc, nameof(scheduledAtUtc));
        TimeZoneId = TimeZoneId.From(timeZoneId.Value);
        ChangedByUserId = DomainGuard.RequiredText(changedByUserId, nameof(changedByUserId), 450);
        Reason = DomainGuard.RequiredText(reason, nameof(reason), 1024);
        ChangedAtUtc = DomainGuard.Utc(changedAtUtc, nameof(changedAtUtc));
    }

    public Guid Id { get; private set; }
    public DateTimeOffset PreviousScheduledAtUtc { get; private set; }
    public TimeZoneId PreviousTimeZoneId { get; private set; }
    public DateTimeOffset ScheduledAtUtc { get; private set; }
    public TimeZoneId TimeZoneId { get; private set; }
    public string ChangedByUserId { get; private set; }
    public string Reason { get; private set; }
    public DateTimeOffset ChangedAtUtc { get; private set; }
}
