using AutoCast.Application.Planning;
using AutoCast.Domain.Channels;
using AutoCast.Domain.Common;
using AutoCast.Domain.Enums;
using AutoCast.Tests.Domain;
using AutoCast.Tests.Support.Fakes;

namespace AutoCast.Tests.Application;

/// <summary>
/// Tests for <see cref="ProductionSchedulingService"/> covering idempotent idea acceptance and
/// scheduling, repeated-request duplicate prevention, and authorization (TASK-PLAN-05).
/// </summary>
public sealed class ProductionSchedulingServiceTests
{
    private const string OwnerUserId = "owner-user";
    private const string OtherUserId = "other-user";
    private static readonly TimeZoneId LosAngeles = TimeZoneId.From("America/Los_Angeles");

    [Fact]
    public async Task AcceptIdeaAsync_creates_exactly_one_production_across_repeated_calls()
    {
        var (service, channel, idea) = CreateHarness();

        var first = await service.AcceptIdeaAsync(channel.Id, OwnerUserId, idea.Id, DomainTestData.At(1), CancellationToken.None);
        var second = await service.AcceptIdeaAsync(channel.Id, OwnerUserId, idea.Id, DomainTestData.At(2), CancellationToken.None);

        Assert.Equal(first.Id, second.Id);
        Assert.Single(channel.Productions);
        Assert.Equal(ContentIdeaStatus.InProduction, channel.GetIdea(idea.Id).Status);
    }

    [Fact]
    public async Task ScheduleIdeaAsync_creates_exactly_one_production_across_repeated_calls()
    {
        var (service, channel, idea) = CreateHarness();

        var first = await service.ScheduleIdeaAsync(
            channel.Id, OwnerUserId, idea.Id, new DateOnly(2026, 1, 15), new TimeOnly(18, 0), LosAngeles, "Schedule", DomainTestData.At(1), CancellationToken.None);
        var second = await service.ScheduleIdeaAsync(
            channel.Id, OwnerUserId, idea.Id, new DateOnly(2026, 1, 20), new TimeOnly(9, 0), LosAngeles, "Move", DomainTestData.At(2), CancellationToken.None);

        Assert.Equal(first.Id, second.Id);
        Assert.Single(channel.Productions);
        var slot = Assert.Single(channel.Calendar.Slots);
        Assert.Equal(new DateTimeOffset(2026, 1, 20, 17, 0, 0, TimeSpan.Zero), slot.ScheduledAtUtc);
    }

    [Fact]
    public async Task AcceptIdeaAsync_throws_unauthorized_for_a_non_owning_actor()
    {
        var (service, channel, idea) = CreateHarness();

        await Assert.ThrowsAsync<UnauthorizedAccessException>(
            () => service.AcceptIdeaAsync(channel.Id, OtherUserId, idea.Id, DomainTestData.At(1), CancellationToken.None));
    }

    [Fact]
    public async Task AcceptIdeaAsync_throws_invalid_operation_when_the_channel_does_not_exist()
    {
        var repository = new InMemoryChannelRepository();
        var service = new ProductionSchedulingService(repository);

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => service.AcceptIdeaAsync(Guid.NewGuid(), OwnerUserId, Guid.NewGuid(), DomainTestData.At(1), CancellationToken.None));
    }

    private static (ProductionSchedulingService Service, Channel Channel, ContentIdea Idea) CreateHarness()
    {
        var repository = new InMemoryChannelRepository();
        var channel = DomainTestData.CreateChannel(OwnerUserId);
        var idea = channel.AddIdea(
            "Rainbows",
            "Explain refraction",
            "A familiar optical effect",
            "General audience",
            600,
            ContentIdeaProvenance.Manual("editor"),
            DomainTestData.At(1));
        repository.Seed(channel);
        return (new ProductionSchedulingService(repository), channel, idea);
    }
}
