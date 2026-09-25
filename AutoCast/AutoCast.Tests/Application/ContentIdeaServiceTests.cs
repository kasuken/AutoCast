using AutoCast.Application.Planning;
using AutoCast.Domain.Channels;
using AutoCast.Domain.Enums;
using AutoCast.Tests.Domain;
using AutoCast.Tests.Support.Fakes;

namespace AutoCast.Tests.Application;

/// <summary>
/// Tests for <see cref="ContentIdeaService"/> covering listing, editing, rejection (with and
/// without a retained memory), regeneration, and authorization (TASK-PLAN-04).
/// </summary>
public sealed class ContentIdeaServiceTests
{
    private const string OwnerUserId = "owner-user";
    private const string OtherUserId = "other-user";

    [Fact]
    public async Task GetIdeasAsync_returns_ideas_most_recently_created_first()
    {
        var (service, channel) = CreateHarness();
        var older = AddIdea(channel, "Older topic", DomainTestData.At(1));
        var newer = AddIdea(channel, "Newer topic", DomainTestData.At(2));

        var ideas = await service.GetIdeasAsync(channel.Id, OwnerUserId, CancellationToken.None);

        Assert.Equal([newer.Id, older.Id], ideas.Select(idea => idea.Id));
    }

    [Fact]
    public async Task EditIdeaAsync_updates_the_ideas_details()
    {
        var (service, channel) = CreateHarness();
        var idea = AddIdea(channel, "Original topic", DomainTestData.At(1));

        var updated = await service.EditIdeaAsync(
            channel.Id, OwnerUserId, idea.Id, "Updated topic", "New angle", "New rationale", "New audience", 300, DomainTestData.At(2), CancellationToken.None);

        Assert.Equal("Updated topic", updated.Topic);
        Assert.Equal(300, updated.ExpectedDurationSeconds);
    }

    [Fact]
    public async Task RejectIdeaAsync_marks_the_idea_rejected_and_never_creates_a_production()
    {
        var (service, channel) = CreateHarness();
        var idea = AddIdea(channel, "Some topic", DomainTestData.At(1));

        var rejected = await service.RejectIdeaAsync(channel.Id, OwnerUserId, idea.Id, "Not a fit", DomainTestData.At(2), CancellationToken.None);

        Assert.Equal(ContentIdeaStatus.Rejected, rejected.Status);
        Assert.Empty(channel.Productions);
    }

    [Fact]
    public async Task RejectIdeaAsync_with_a_reason_retains_an_avoid_topic_channel_memory()
    {
        var (service, channel) = CreateHarness();
        var idea = AddIdea(channel, "Clickbait tech takes", DomainTestData.At(1));

        await service.RejectIdeaAsync(channel.Id, OwnerUserId, idea.Id, "Too sensational for our audience", DomainTestData.At(2), CancellationToken.None);

        var memory = Assert.Single(channel.Memory);
        Assert.Equal(ChannelMemoryKind.AvoidTopic, memory.Kind);
        Assert.Equal("Too sensational for our audience", memory.Content);
        Assert.Equal("Clickbait tech takes", memory.SourceReference);
    }

    [Fact]
    public async Task RejectIdeaAsync_without_a_reason_does_not_add_a_channel_memory()
    {
        var (service, channel) = CreateHarness();
        var idea = AddIdea(channel, "Some topic", DomainTestData.At(1));

        await service.RejectIdeaAsync(channel.Id, OwnerUserId, idea.Id, reason: null, DomainTestData.At(2), CancellationToken.None);

        Assert.Empty(channel.Memory);
    }

    [Fact]
    public async Task RegenerateIdeaAsync_rejects_the_original_and_generates_a_replacement()
    {
        var (service, channel) = CreateHarness();
        var idea = AddIdea(channel, "Stale topic", DomainTestData.At(1));

        var outcome = await service.RegenerateIdeaAsync(channel.Id, OwnerUserId, idea.Id, "Needs a fresher angle", DomainTestData.At(2), CancellationToken.None);

        Assert.True(outcome.Success);
        Assert.NotNull(outcome.Idea);
        Assert.NotEqual(idea.Id, outcome.Idea!.Id);
        Assert.Equal(ContentIdeaStatus.Rejected, channel.GetIdea(idea.Id).Status);
        Assert.Contains(channel.Ideas, candidate => candidate.Id == outcome.Idea.Id);
    }

    [Fact]
    public async Task RegenerateIdeaAsync_still_rejects_the_original_when_generation_fails()
    {
        var repository = new InMemoryChannelRepository();
        var channel = DomainTestData.CreateChannel(OwnerUserId);
        var idea = AddIdea(channel, "Stale topic", DomainTestData.At(1));
        repository.Seed(channel);
        var provider = new FakeLlmProvider();
        provider.TopicBehavior.Mode = FakeProviderBehaviorMode.Fail;
        var topicGenerationService = new TopicGenerationService(repository, provider);
        var service = new ContentIdeaService(repository, topicGenerationService);

        var outcome = await service.RegenerateIdeaAsync(channel.Id, OwnerUserId, idea.Id, null, DomainTestData.At(2), CancellationToken.None);

        Assert.False(outcome.Success);
        Assert.Equal(ContentIdeaStatus.Rejected, channel.GetIdea(idea.Id).Status);
    }

    [Fact]
    public async Task GetIdeasAsync_throws_unauthorized_for_a_non_owning_actor()
    {
        var (service, channel) = CreateHarness();

        await Assert.ThrowsAsync<UnauthorizedAccessException>(
            () => service.GetIdeasAsync(channel.Id, OtherUserId, CancellationToken.None));
    }

    [Fact]
    public async Task EditIdeaAsync_throws_unauthorized_for_a_non_owning_actor()
    {
        var (service, channel) = CreateHarness();
        var idea = AddIdea(channel, "Some topic", DomainTestData.At(1));

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.EditIdeaAsync(
            channel.Id, OtherUserId, idea.Id, "New topic", "Angle", "Rationale", "Audience", 300, DomainTestData.At(2), CancellationToken.None));
    }

    [Fact]
    public async Task RejectIdeaAsync_throws_unauthorized_for_a_non_owning_actor()
    {
        var (service, channel) = CreateHarness();
        var idea = AddIdea(channel, "Some topic", DomainTestData.At(1));

        await Assert.ThrowsAsync<UnauthorizedAccessException>(
            () => service.RejectIdeaAsync(channel.Id, OtherUserId, idea.Id, "reason", DomainTestData.At(2), CancellationToken.None));
    }

    [Fact]
    public async Task RegenerateIdeaAsync_throws_unauthorized_for_a_non_owning_actor()
    {
        var (service, channel) = CreateHarness();
        var idea = AddIdea(channel, "Some topic", DomainTestData.At(1));

        await Assert.ThrowsAsync<UnauthorizedAccessException>(
            () => service.RegenerateIdeaAsync(channel.Id, OtherUserId, idea.Id, "reason", DomainTestData.At(2), CancellationToken.None));
    }

    private static ContentIdea AddIdea(Channel channel, string topic, DateTimeOffset createdAtUtc) =>
        channel.AddIdea(topic, "Angle", "Rationale", "Audience", 300, ContentIdeaProvenance.Manual("editor"), createdAtUtc);

    private static (ContentIdeaService Service, Channel Channel) CreateHarness()
    {
        var repository = new InMemoryChannelRepository();
        var channel = DomainTestData.CreateChannel(OwnerUserId);
        repository.Seed(channel);
        var topicGenerationService = new TopicGenerationService(repository, new FakeLlmProvider());
        return (new ContentIdeaService(repository, topicGenerationService), channel);
    }
}
