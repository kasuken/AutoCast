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

    public override string ToString() => Value;
}
