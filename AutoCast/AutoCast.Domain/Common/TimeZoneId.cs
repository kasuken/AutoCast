using TimeZoneConverter;

namespace AutoCast.Domain.Common;

/// <summary>
/// A Windows or IANA time-zone identifier that can be resolved on supported hosts.
/// </summary>
public readonly record struct TimeZoneId
{
    private TimeZoneId(string value)
    {
        Value = value;
    }

    public string Value { get; }

    public static TimeZoneId From(string value)
    {
        var id = DomainGuard.RequiredText(value, nameof(value), maximumLength: 128);
        if (!TZConvert.TryGetTimeZoneInfo(id, out _))
        {
            throw new ArgumentException(
                "A valid Windows or IANA time-zone identifier is required.",
                nameof(value));
        }

        return new TimeZoneId(id);
    }

    /// <summary>
    /// Resolves a local wall-clock date and time in this time zone to the corresponding UTC
    /// instant, explicitly and deterministically handling DST gaps and overlaps rather than
    /// leaving them to platform-dependent default behavior:
    /// <list type="bullet">
    /// <item>
    /// <b>Gap</b> (the wall-clock time does not exist, e.g. a "spring forward" transition): resolves
    /// to the instant one hour later using the offset that applies once the gap has passed - i.e.
    /// treats the requested time as if the clocks had already jumped forward. This assumes the
    /// standard one-hour DST transition, which covers every time zone currently observed.
    /// </item>
    /// <item>
    /// <b>Overlap</b> (the wall-clock time occurs twice, e.g. a "fall back" transition): resolves to
    /// the second (post-transition, standard-time) occurrence, matching
    /// <see cref="TimeZoneInfo.GetUtcOffset(DateTime)"/>'s own default resolution for ambiguous times.
    /// </item>
    /// </list>
    /// </summary>
    /// <param name="localDate">The local calendar date.</param>
    /// <param name="localTime">The local wall-clock time of day.</param>
    /// <returns>The corresponding UTC instant.</returns>
    public DateTimeOffset ToUtcInstant(DateOnly localDate, TimeOnly localTime)
    {
        var timeZoneInfo = TZConvert.GetTimeZoneInfo(Value);
        var local = localDate.ToDateTime(localTime, DateTimeKind.Unspecified);

        if (timeZoneInfo.IsInvalidTime(local))
        {
            var afterGap = local.AddHours(1);
            var offsetAfterGap = timeZoneInfo.GetUtcOffset(DateTime.SpecifyKind(afterGap, DateTimeKind.Unspecified));
            return new DateTimeOffset(afterGap, offsetAfterGap).ToUniversalTime();
        }

        var offset = timeZoneInfo.GetUtcOffset(local);
        return new DateTimeOffset(local, offset).ToUniversalTime();
    }

    public override string ToString() => Value;
}
