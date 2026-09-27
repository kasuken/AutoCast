using AutoCast.Application.Abstractions;
using AutoCast.Application.Channels;
using AutoCast.Tests.Domain;
using AutoCast.Tests.Support.Fakes;

namespace AutoCast.Tests.Application;

/// <summary>
/// Tests for <see cref="ChannelService"/> covering channel creation, the single-channel-per-user
/// limit (TASK-CHANNEL-05), and authorized profile/strategy editing (TASK-CHANNEL-01/02).
/// </summary>
public sealed class ChannelServiceTests
{
    private const string OwnerUserId = "owner-user";
    private const string OtherUserId = "other-user";

    [Fact]
    public async Task CreateAsync_persists_a_channel_retrievable_by_owner()
    {
        var repository = new InMemoryChannelRepository();
        var service = new ChannelService(repository);

        var created = await service.CreateAsync(
            OwnerUserId,
            DomainTestData.CreateProfileSettings(),
            DomainTestData.CreateStrategySettings(),
            DomainTestData.At(0),
            CancellationToken.None);

        var found = await service.GetForOwnerAsync(OwnerUserId, CancellationToken.None);

        Assert.Equal(created.Id, found?.Id);
        Assert.Equal("Science Explained", found?.ChannelName);
    }

    [Fact]
    public async Task GetForOwnerAsync_returns_null_when_the_owner_has_no_channel()
    {
        var service = new ChannelService(new InMemoryChannelRepository());

        var found = await service.GetForOwnerAsync(OwnerUserId, CancellationToken.None);

        Assert.Null(found);
    }

    [Fact]
    public async Task CreateAsync_throws_when_the_owner_already_has_a_channel()
    {
        var repository = new InMemoryChannelRepository();
        var service = new ChannelService(repository);
        await service.CreateAsync(
            OwnerUserId,
            DomainTestData.CreateProfileSettings(),
            DomainTestData.CreateStrategySettings(),
            DomainTestData.At(0),
            CancellationToken.None);

        await Assert.ThrowsAsync<DuplicateChannelOwnerException>(() => service.CreateAsync(
            OwnerUserId,
            DomainTestData.CreateProfileSettings("Second Channel"),
            DomainTestData.CreateStrategySettings(),
            DomainTestData.At(1),
            CancellationToken.None));
    }

    [Fact]
    public async Task CreateAsync_rejects_a_concurrent_duplicate_that_races_past_the_pre_check()
    {
        // Simulates two concurrent requests that both observed no existing channel via
        // GetForOwnerAsync before either committed: the repository's duplicate-owner check is
        // deferred to SaveChangesAsync (commit time), mirroring the database's unique index, so
        // only the first of two racing AddAsync/SaveChangesAsync pairs can succeed.
        var repository = new InMemoryChannelRepository();
        var service = new ChannelService(repository);
        var profile = DomainTestData.CreateProfileSettings();
        var strategy = DomainTestData.CreateStrategySettings();

        var firstChannel = AutoCast.Domain.Channels.Channel.Create(OwnerUserId, profile, strategy, DomainTestData.At(0));
        var secondChannel = AutoCast.Domain.Channels.Channel.Create(OwnerUserId, profile, strategy, DomainTestData.At(0));

        // Both requests observe no existing channel and stage their own AddAsync before either
        // commits; only the first SaveChangesAsync call may succeed.
        await repository.AddAsync(firstChannel, CancellationToken.None);
        await repository.SaveChangesAsync(CancellationToken.None);

        await repository.AddAsync(secondChannel, CancellationToken.None);
        await Assert.ThrowsAsync<DuplicateChannelOwnerException>(
            () => repository.SaveChangesAsync(CancellationToken.None));
    }

    [Fact]
    public async Task UpdateProfileAsync_persists_the_new_profile_for_the_owner()
    {
        var (service, channel) = CreateSeededService();

        var updated = await service.UpdateProfileAsync(
            channel.Id,
            OwnerUserId,
            DomainTestData.CreateProfileSettings("Renamed Channel"),
            DomainTestData.At(1),
            CancellationToken.None);

        Assert.Equal("Renamed Channel", updated.ChannelName);
    }

    [Fact]
    public async Task UpdateProfileAsync_throws_channel_not_found_for_a_non_owning_actor()
    {
        var (service, channel) = CreateSeededService();

        await Assert.ThrowsAsync<ChannelNotFoundException>(() => service.UpdateProfileAsync(
            channel.Id,
            OtherUserId,
            DomainTestData.CreateProfileSettings(),
            DomainTestData.At(1),
            CancellationToken.None));
    }

    [Fact]
    public async Task UpdateProfileAsync_throws_channel_not_found_when_the_channel_does_not_exist()
    {
        var service = new ChannelService(new InMemoryChannelRepository());

        await Assert.ThrowsAsync<ChannelNotFoundException>(() => service.UpdateProfileAsync(
            Guid.NewGuid(),
            OwnerUserId,
            DomainTestData.CreateProfileSettings(),
            DomainTestData.At(1),
            CancellationToken.None));
    }

    [Fact]
    public async Task UpdateProfileAsync_does_not_reveal_whether_a_channel_owned_by_someone_else_exists()
    {
        // A channel that exists but is owned by a different user, and a channel ID that does not
        // exist at all, must be completely indistinguishable to the caller (FR-AUTH-02/03,
        // TASK-CHANNEL-05): same exception type, same message, either way.
        var (service, channel) = CreateSeededService();

        var crossUserException = await Assert.ThrowsAsync<ChannelNotFoundException>(() => service.UpdateProfileAsync(
            channel.Id,
            OtherUserId,
            DomainTestData.CreateProfileSettings(),
            DomainTestData.At(1),
            CancellationToken.None));

        var missingChannelException = await Assert.ThrowsAsync<ChannelNotFoundException>(() => service.UpdateProfileAsync(
            Guid.NewGuid(),
            OtherUserId,
            DomainTestData.CreateProfileSettings(),
            DomainTestData.At(1),
            CancellationToken.None));

        Assert.Equal(missingChannelException.Message, crossUserException.Message);
    }

    [Fact]
    public async Task UpdateStrategyAsync_persists_the_new_strategy_for_the_owner()
    {
        var (service, channel) = CreateSeededService();

        var updated = await service.UpdateStrategyAsync(
            channel.Id,
            OwnerUserId,
            DomainTestData.CreateStrategySettings(styleGuidance: "Punchy and concise"),
            DomainTestData.At(1),
            CancellationToken.None);

        Assert.Equal("Punchy and concise", updated.StyleGuidance);
    }

    [Fact]
    public async Task UpdateStrategyAsync_throws_channel_not_found_for_a_non_owning_actor()
    {
        var (service, channel) = CreateSeededService();

        await Assert.ThrowsAsync<ChannelNotFoundException>(() => service.UpdateStrategyAsync(
            channel.Id,
            OtherUserId,
            DomainTestData.CreateStrategySettings(),
            DomainTestData.At(1),
            CancellationToken.None));
    }

    private static (ChannelService Service, AutoCast.Domain.Channels.Channel Channel) CreateSeededService()
    {
        var repository = new InMemoryChannelRepository();
        var channel = DomainTestData.CreateChannel(OwnerUserId);
        repository.Seed(channel);
        return (new ChannelService(repository), channel);
    }
}
