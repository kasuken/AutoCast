using AutoCast.Application.Abstractions;
using AutoCast.Application.Metadata;
using AutoCast.Domain.Channels;
using AutoCast.Domain.Productions;
using AutoCast.Tests.Domain;
using AutoCast.Tests.Support.Fakes;

namespace AutoCast.Tests.Application;

public sealed class TitleHistoryServiceTests
{
    [Fact]
    public async Task GetTitleHistoryAsync_ReturnsEveryCandidateAcrossVersionsOrderedByVersionThenGenerationOrder()
    {
        var (channelRepository, workflowRepository, production) = CreateFixture();

        var metadataV1 = production.AddPublicationMetadata(
            "Description v1", ["tag"], ["#tag"], "prompt", null, null, "short", null, DomainTestData.At(10));
        var titleA = production.AddTitleCandidate(metadataV1.Id, "Title A", "curiosity", DomainTestData.At(11));
        var titleB = production.AddTitleCandidate(metadataV1.Id, "Title B", "how-to", DomainTestData.At(12));
        production.SelectTitleCandidate(metadataV1.Id, titleB.Id, DomainTestData.At(13));

        var metadataV2 = production.AddPublicationMetadata(
            "Description v2", ["tag"], ["#tag"], "prompt", null, null, "short", null, DomainTestData.At(20));
        var titleC = production.AddTitleCandidate(metadataV2.Id, "Title C", "number-list", DomainTestData.At(21));
        production.SelectTitleCandidate(metadataV2.Id, titleC.Id, DomainTestData.At(22));

        var service = new TitleHistoryService(workflowRepository, channelRepository);

        var history = await service.GetTitleHistoryAsync(production.Id, "test-user", CancellationToken.None);

        Assert.Equal(3, history.Count);
        Assert.Equal(["Title A", "Title B", "Title C"], history.Select(entry => entry.Title));
        Assert.Equal([1, 1, 2], history.Select(entry => entry.MetadataVersionNumber));
        Assert.False(history.Single(entry => entry.Title == "Title A").WasSelected);
        Assert.True(history.Single(entry => entry.Title == "Title B").WasSelected);
        Assert.True(history.Single(entry => entry.Title == "Title C").WasSelected);
    }

    [Fact]
    public async Task GetTitleHistoryAsync_WhenNoMetadataExists_ReturnsEmpty()
    {
        var (channelRepository, workflowRepository, production) = CreateFixture();
        var service = new TitleHistoryService(workflowRepository, channelRepository);

        var history = await service.GetTitleHistoryAsync(production.Id, "test-user", CancellationToken.None);

        Assert.Empty(history);
    }

    [Fact]
    public async Task GetTitleHistoryAsync_WhenActorDoesNotOwnProduction_ThrowsProductionNotFound()
    {
        var (channelRepository, workflowRepository, production) = CreateFixture();
        var service = new TitleHistoryService(workflowRepository, channelRepository);

        await Assert.ThrowsAsync<ProductionNotFoundException>(
            () => service.GetTitleHistoryAsync(production.Id, "someone-else", CancellationToken.None));
    }

    private static (InMemoryChannelRepository ChannelRepository, InMemoryWorkflowExecutionRepository WorkflowRepository, Production Production) CreateFixture()
    {
        var channel = DomainTestData.CreateChannel();
        var idea = channel.AddIdea(
            "Rainbows", "Explain refraction", "A familiar optical effect", "General audience", 600,
            ContentIdeaProvenance.Manual("editor"), DomainTestData.At(1));
        var production = channel.AcceptIdeaAndCreateProduction(idea.Id, DomainTestData.At(2));
        var channelRepository = new InMemoryChannelRepository();
        channelRepository.Seed(channel);
        var workflowRepository = new InMemoryWorkflowExecutionRepository(production);
        return (channelRepository, workflowRepository, production);
    }
}
