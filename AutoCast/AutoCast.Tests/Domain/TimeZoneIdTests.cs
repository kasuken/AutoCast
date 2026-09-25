using AutoCast.Domain.Common;

namespace AutoCast.Tests.Domain;

/// <summary>
/// Tests for <see cref="TimeZoneId.ToUtcInstant"/> covering ordinary conversion plus explicit DST
/// gap and overlap handling (TASK-PLAN-01, TASK-CHANNEL-03).
/// </summary>
public sealed class TimeZoneIdTests
{
    [Fact]
    public void ToUtcInstant_converts_an_ordinary_local_time_using_the_zones_offset()
    {
        var timeZone = TimeZoneId.From("America/Los_Angeles");

        var utc = timeZone.ToUtcInstant(new DateOnly(2026, 1, 15), new TimeOnly(18, 0));

        // Mid-January is standard time in Los Angeles (UTC-8).
        Assert.Equal(new DateTimeOffset(2026, 1, 16, 2, 0, 0, TimeSpan.Zero), utc);
    }

    [Fact]
    public void ToUtcInstant_resolves_a_spring_forward_gap_to_the_instant_after_the_gap()
    {
        var timeZone = TimeZoneId.From("America/New_York");

        // 2026-03-08 02:00 America/New_York is the moment clocks jump to 03:00; 02:30 never occurs.
        var utc = timeZone.ToUtcInstant(new DateOnly(2026, 3, 8), new TimeOnly(2, 30));

        // Resolves as if the wall clock had already advanced past the gap (EDT, UTC-4): 03:30 EDT = 07:30 UTC.
        Assert.Equal(new DateTimeOffset(2026, 3, 8, 7, 30, 0, TimeSpan.Zero), utc);
    }

    [Fact]
    public void ToUtcInstant_resolves_a_fall_back_overlap_to_the_second_occurrence()
    {
        var timeZone = TimeZoneId.From("America/New_York");

        // 2026-11-01 01:30 America/New_York occurs twice: once at EDT (UTC-4), once at EST (UTC-5)
        // after clocks fall back at 02:00 EDT -> 01:00 EST.
        var utc = timeZone.ToUtcInstant(new DateOnly(2026, 11, 1), new TimeOnly(1, 30));

        // Resolves to the second (standard-time, EST/UTC-5) occurrence: 01:30 EST = 06:30 UTC.
        Assert.Equal(new DateTimeOffset(2026, 11, 1, 6, 30, 0, TimeSpan.Zero), utc);
    }

    [Fact]
    public void ToUtcInstant_returns_a_zero_utc_offset_instant_accepted_by_domain_guard()
    {
        var timeZone = TimeZoneId.From("Europe/Paris");

        var utc = timeZone.ToUtcInstant(new DateOnly(2026, 6, 1), new TimeOnly(9, 0));

        Assert.Equal(TimeSpan.Zero, utc.Offset);
    }
}
