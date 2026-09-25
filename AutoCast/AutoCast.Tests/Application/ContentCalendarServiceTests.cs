using AutoCast.Application.Planning;
using AutoCast.Domain.Common;
using AutoCast.Domain.Enums;
using AutoCast.Tests.Domain;
using AutoCast.Tests.Support.Fakes;

namespace AutoCast.Tests.Application;

/// <summary>
/// Tests for <see cref="ContentCalendarService"/> covering local-time-to-UTC slot scheduling,
/// moving, cancelling, double-booking rejection, and authorization (TASK-PLAN-01).
/// </summary>
public sealed class ContentCalendarServiceTests
{
    private const string OwnerUserId = "owner-user";
    private const string OtherUserId = "other-user";
    private static readonly TimeZoneId LosAngeles = TimeZoneId.From("America/Los_Angeles");

    [Fact]
    public async Task ScheduleSlotAsync_resolves_local_time_to_the_correct_utc_instant()
    {
        var (service, channel) = CreateSeededService();

        var slot = await service.ScheduleSlotAsync(
            channel.Id, OwnerUserId, new DateOnly(2026, 1, 15), new TimeOnly(18, 0), LosAngeles, DomainTestData.At(1), CancellationToken.None);

        Assert.Equal(new DateTimeOffset(2026, 1, 16, 2, 0, 0, TimeSpan.Zero), slot.ScheduledAtUtc);
        Assert.Equal(CalendarSlotStatus.Planned, slot.Status);
    }

    [Fact]
    public async Task ScheduleSlotAsync_rejects_a_second_planned_slot_at_the_same_resolved_instant()
    {
        var (service, channel) = CreateSeededService();
        await service.ScheduleSlotAsync(
            channel.Id, OwnerUserId, new DateOnly(2026, 1, 15), new TimeOnly(18, 0), LosAngeles, DomainTestData.At(1), CancellationToken.None);

        await Assert.ThrowsAsync<DomainRuleViolationException>(() => service.ScheduleSlotAsync(
            channel.Id, OwnerUserId, new DateOnly(2026, 1, 15), new TimeOnly(18, 0), LosAngeles, DomainTestData.At(2), CancellationToken.None));
    }

    [Fact]
    public async Task MoveSlotAsync_reschedules_to_the_new_resolved_utc_instant()
    {
        var (service, channel) = CreateSeededService();
        var slot = await service.ScheduleSlotAsync(
            channel.Id, OwnerUserId, new DateOnly(2026, 1, 15), new TimeOnly(18, 0), LosAngeles, DomainTestData.At(1), CancellationToken.None);

        var moved = await service.MoveSlotAsync(
            channel.Id, OwnerUserId, slot.Id, new DateOnly(2026, 1, 17), new TimeOnly(9, 0), LosAngeles, "Avoid a holiday", DomainTestData.At(2), CancellationToken.None);

        Assert.Equal(new DateTimeOffset(2026, 1, 17, 17, 0, 0, TimeSpan.Zero), moved.ScheduledAtUtc);
    }

    [Fact]
    public async Task CancelSlotAsync_marks_the_slot_cancelled()
    {
        var (service, channel) = CreateSeededService();
        var slot = await service.ScheduleSlotAsync(
            channel.Id, OwnerUserId, new DateOnly(2026, 1, 15), new TimeOnly(18, 0), LosAngeles, DomainTestData.At(1), CancellationToken.None);

        await service.CancelSlotAsync(channel.Id, OwnerUserId, slot.Id, DomainTestData.At(2), CancellationToken.None);

        var slots = await service.GetSlotsAsync(
            channel.Id,
            OwnerUserId,
            new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero),
            new DateTimeOffset(2026, 2, 1, 0, 0, 0, TimeSpan.Zero),
            CancellationToken.None);
        Assert.Equal(CalendarSlotStatus.Cancelled, Assert.Single(slots).Status);
    }

    [Fact]
    public async Task GetSlotsAsync_only_returns_slots_within_the_requested_range()
    {
        var (service, channel) = CreateSeededService();
        await service.ScheduleSlotAsync(
            channel.Id, OwnerUserId, new DateOnly(2026, 1, 15), new TimeOnly(18, 0), LosAngeles, DomainTestData.At(1), CancellationToken.None);
        await service.ScheduleSlotAsync(
            channel.Id, OwnerUserId, new DateOnly(2026, 2, 15), new TimeOnly(18, 0), LosAngeles, DomainTestData.At(2), CancellationToken.None);

        var slots = await service.GetSlotsAsync(
            channel.Id,
            OwnerUserId,
            new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero),
            new DateTimeOffset(2026, 2, 1, 0, 0, 0, TimeSpan.Zero),
            CancellationToken.None);

        Assert.Single(slots);
    }

    [Fact]
    public async Task ScheduleSlotAsync_throws_unauthorized_for_a_non_owning_actor()
    {
        var (service, channel) = CreateSeededService();

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.ScheduleSlotAsync(
            channel.Id, OtherUserId, new DateOnly(2026, 1, 15), new TimeOnly(18, 0), LosAngeles, DomainTestData.At(1), CancellationToken.None));
    }

    [Fact]
    public async Task MoveSlotAsync_throws_unauthorized_for_a_non_owning_actor()
    {
        var (service, channel) = CreateSeededService();
        var slot = await service.ScheduleSlotAsync(
            channel.Id, OwnerUserId, new DateOnly(2026, 1, 15), new TimeOnly(18, 0), LosAngeles, DomainTestData.At(1), CancellationToken.None);

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.MoveSlotAsync(
            channel.Id, OtherUserId, slot.Id, new DateOnly(2026, 1, 17), new TimeOnly(9, 0), LosAngeles, "Move", DomainTestData.At(2), CancellationToken.None));
    }

    [Fact]
    public async Task CancelSlotAsync_throws_unauthorized_for_a_non_owning_actor()
    {
        var (service, channel) = CreateSeededService();
        var slot = await service.ScheduleSlotAsync(
            channel.Id, OwnerUserId, new DateOnly(2026, 1, 15), new TimeOnly(18, 0), LosAngeles, DomainTestData.At(1), CancellationToken.None);

        await Assert.ThrowsAsync<UnauthorizedAccessException>(
            () => service.CancelSlotAsync(channel.Id, OtherUserId, slot.Id, DomainTestData.At(2), CancellationToken.None));
    }

    [Fact]
    public async Task ScheduleSlotAsync_resolves_a_spring_forward_gap_to_the_instant_after_the_gap()
    {
        var (service, channel) = CreateSeededService();
        var newYork = TimeZoneId.From("America/New_York");

        // 2026-03-08 02:30 America/New_York never occurs (the gap when clocks jump to 03:00).
        var slot = await service.ScheduleSlotAsync(
            channel.Id, OwnerUserId, new DateOnly(2026, 3, 8), new TimeOnly(2, 30), newYork, DomainTestData.At(1), CancellationToken.None);

        Assert.Equal(new DateTimeOffset(2026, 3, 8, 7, 30, 0, TimeSpan.Zero), slot.ScheduledAtUtc);
    }

    [Fact]
    public async Task ScheduleSlotAsync_resolves_a_fall_back_overlap_to_the_second_occurrence()
    {
        var (service, channel) = CreateSeededService();
        var newYork = TimeZoneId.From("America/New_York");

        // 2026-11-01 01:30 America/New_York occurs twice; resolves to the later (EST) occurrence.
        var slot = await service.ScheduleSlotAsync(
            channel.Id, OwnerUserId, new DateOnly(2026, 11, 1), new TimeOnly(1, 30), newYork, DomainTestData.At(1), CancellationToken.None);

        Assert.Equal(new DateTimeOffset(2026, 11, 1, 6, 30, 0, TimeSpan.Zero), slot.ScheduledAtUtc);
    }

    private static (ContentCalendarService Service, AutoCast.Domain.Channels.Channel Channel) CreateSeededService()
    {
        var repository = new InMemoryChannelRepository();
        var channel = DomainTestData.CreateChannel(OwnerUserId);
        repository.Seed(channel);
        return (new ContentCalendarService(repository), channel);
    }
}
