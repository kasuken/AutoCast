using AutoCast.Application.Abstractions;
using AutoCast.Application.Metadata;
using AutoCast.Application.Workflow;
using AutoCast.Domain.Channels;
using AutoCast.Domain.Enums;
using AutoCast.Domain.Productions;
using AutoCast.Infrastructure.Storage;
using AutoCast.Tests.Domain;
using AutoCast.Tests.Support.Fakes;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace AutoCast.Tests.Application;

public sealed class ThumbnailSelectionServiceTests : IDisposable
{
    private readonly string _storageRoot = Path.Combine(Path.GetTempPath(), "autocast-tests", Guid.NewGuid().ToString("N"));

    [Fact]
    public async Task SelectCandidateAsync_WhenCandidateIsReadyAndChecksumMatches_SelectsIt()
    {
        var (channelRepository, workflowRepository, production, storage) = await CreateFixtureWithThumbnailAsync();
        var service = CreateService(channelRepository, workflowRepository, storage);
        var thumbnail = production.Thumbnails.Single();
        var candidate = thumbnail.Candidates.First();

        var snapshot = await service.SelectCandidateAsync(production.Id, thumbnail.Id, candidate.Id, "test-user", CancellationToken.None);

        Assert.Equal(candidate.Id, snapshot.SelectedCandidateId);
        Assert.Equal(ThumbnailCandidateStatus.Selected, thumbnail.Candidates.Single(c => c.Id == candidate.Id).Status);
    }

    [Fact]
    public async Task SelectCandidateAsync_WhenActorDoesNotOwnChannel_ThrowsUnauthorized()
    {
        var (channelRepository, workflowRepository, production, storage) = await CreateFixtureWithThumbnailAsync();
        var service = CreateService(channelRepository, workflowRepository, storage);
        var thumbnail = production.Thumbnails.Single();
        var candidate = thumbnail.Candidates.First();

        await Assert.ThrowsAsync<UnauthorizedAccessException>(
            () => service.SelectCandidateAsync(production.Id, thumbnail.Id, candidate.Id, "someone-else", CancellationToken.None));
    }

    [Fact]
    public async Task SelectCandidateAsync_WhenCandidateAssetIsMissingFromStorage_ThrowsUnavailable()
    {
        var (channelRepository, workflowRepository, production, storage) = await CreateFixtureWithThumbnailAsync();
        var service = CreateService(channelRepository, workflowRepository, storage);
        var thumbnail = production.Thumbnails.Single();
        var candidate = thumbnail.Candidates.First();
        var asset = production.GetAsset(candidate.AssetId!.Value);

        DeleteStoredAsset(asset.Uri);

        await Assert.ThrowsAsync<ThumbnailCandidateUnavailableException>(
            () => service.SelectCandidateAsync(production.Id, thumbnail.Id, candidate.Id, "test-user", CancellationToken.None));
    }

    [Fact]
    public async Task SelectCandidateAsync_WhenCandidateAssetChecksumNoLongerMatches_ThrowsUnavailable()
    {
        var (channelRepository, workflowRepository, production, storage) = await CreateFixtureWithThumbnailAsync();
        var service = CreateService(channelRepository, workflowRepository, storage);
        var thumbnail = production.Thumbnails.Single();
        var candidate = thumbnail.Candidates.First();
        var asset = production.GetAsset(candidate.AssetId!.Value);

        CorruptStoredAsset(asset.Uri);

        await Assert.ThrowsAsync<ThumbnailCandidateUnavailableException>(
            () => service.SelectCandidateAsync(production.Id, thumbnail.Id, candidate.Id, "test-user", CancellationToken.None));
    }

    [Fact]
    public async Task RegenerateThumbnailsAsync_CreatesANewVersionWithoutMutatingThePrevious()
    {
        var (channelRepository, workflowRepository, production, storage) = await CreateFixtureWithThumbnailAsync();
        var firstVersion = production.Thumbnails.Single();
        var firstCandidateIds = firstVersion.Candidates.Select(c => c.Id).ToArray();
        var job = new GenerateThumbnailsJob(
            workflowRepository, channelRepository, new FakeThumbnailProvider(), storage,
            new MetadataOptions { ThumbnailCandidateCount = 2 }, new FakeTimeProvider(DomainTestData.At(30)),
            NullLogger<GenerateThumbnailsJob>.Instance);
        var service = CreateService(channelRepository, workflowRepository, storage, [job]);

        var snapshot = await service.RegenerateThumbnailsAsync(production.Id, "test-user", CancellationToken.None);

        Assert.Equal(2, production.Thumbnails.Count);
        Assert.Equal(2, snapshot.VersionNumber);
        Assert.Equal(firstVersion.VersionNumber, production.Thumbnails.Single(t => t.Id == firstVersion.Id).VersionNumber);
        Assert.Equal(firstCandidateIds, firstVersion.Candidates.Select(c => c.Id).ToArray());
    }

    [Fact]
    public async Task GetLatestThumbnailAsync_WhenActorDoesNotOwnProduction_ThrowsProductionNotFound()
    {
        var (channelRepository, workflowRepository, production, storage) = await CreateFixtureWithThumbnailAsync();
        var service = CreateService(channelRepository, workflowRepository, storage);

        await Assert.ThrowsAsync<ProductionNotFoundException>(
            () => service.GetLatestThumbnailAsync(production.Id, "someone-else", CancellationToken.None));
    }

    [Fact]
    public async Task GetLatestThumbnailAsync_WhenNoThumbnailExists_ReturnsNull()
    {
        var channel = DomainTestData.CreateChannel();
        var idea = channel.AddIdea(
            "Rainbows", "Explain refraction", "A familiar optical effect", "General audience", 600,
            ContentIdeaProvenance.Manual("editor"), DomainTestData.At(1));
        var production = channel.AcceptIdeaAndCreateProduction(idea.Id, DomainTestData.At(2));
        var channelRepository = new InMemoryChannelRepository();
        channelRepository.Seed(channel);
        var workflowRepository = new InMemoryWorkflowExecutionRepository(production);
        var storage = new LocalFileSystemAssetStorage(_storageRoot);
        var service = CreateService(channelRepository, workflowRepository, storage);

        var snapshot = await service.GetLatestThumbnailAsync(production.Id, "test-user", CancellationToken.None);

        Assert.Null(snapshot);
    }

    private async Task<(InMemoryChannelRepository ChannelRepository, InMemoryWorkflowExecutionRepository WorkflowRepository, Production Production, LocalFileSystemAssetStorage Storage)>
        CreateFixtureWithThumbnailAsync()
    {
        var channel = DomainTestData.CreateChannel();
        var idea = channel.AddIdea(
            "Rainbows", "Explain refraction", "A familiar optical effect", "General audience", 600,
            ContentIdeaProvenance.Manual("editor"), DomainTestData.At(1));
        var production = channel.AcceptIdeaAndCreateProduction(idea.Id, DomainTestData.At(2));

        var script = production.AddScript(
            "Hook sentence.",
            "Intro sentence.",
            [new ScriptSectionDraft(1, "Section", "Narration text.", "Visual direction.")],
            "Conclusion sentence.",
            "Subscribe.",
            DomainTestData.At(3));
        production.RecordScriptReview(script.Id, ReviewDisposition.Pass, "reviewer", [], DomainTestData.At(4));
        production.MarkScriptReady(script.Id, DomainTestData.At(5));

        production.StartWorkflow(DomainTestData.At(6));
        production.StartWorkflowStep(
            production.WorkflowExecutions.Single().Id, MetadataWorkflowStepKeys.GenerateThumbnails, DomainTestData.At(7), null);

        var channelRepository = new InMemoryChannelRepository();
        channelRepository.Seed(channel);
        var workflowRepository = new InMemoryWorkflowExecutionRepository(production);
        var storage = new LocalFileSystemAssetStorage(_storageRoot);

        var job = new GenerateThumbnailsJob(
            workflowRepository, channelRepository, new FakeThumbnailProvider(), storage,
            new MetadataOptions { ThumbnailCandidateCount = 3 }, new FakeTimeProvider(DomainTestData.At(10)),
            NullLogger<GenerateThumbnailsJob>.Instance);
        var execution = production.WorkflowExecutions.Single();
        var step = execution.Steps.Single(s => s.Key == MetadataWorkflowStepKeys.GenerateThumbnails);
        var message = WorkflowStepDispatchMessage.Create(
            production.Id, execution.Id, step.Id, step.Key, step.AttemptNumber, null, DomainTestData.At(11));
        var outcome = await job.RunAsync(message, CancellationToken.None);
        Assert.True(outcome.IsSuccess);

        return (channelRepository, workflowRepository, production, storage);
    }

    private void DeleteStoredAsset(string canonicalPath)
    {
        var fullPath = Path.Combine(_storageRoot, canonicalPath);
        if (File.Exists(fullPath))
        {
            File.Delete(fullPath);
        }

        if (File.Exists(fullPath + ".meta.json"))
        {
            File.Delete(fullPath + ".meta.json");
        }
    }

    private void CorruptStoredAsset(string canonicalPath)
    {
        var fullPath = Path.Combine(_storageRoot, canonicalPath);
        File.WriteAllBytes(fullPath, [9, 9, 9, 9, 9, 9, 9, 9]);
        var metaPath = fullPath + ".meta.json";
        if (File.Exists(metaPath))
        {
            File.Delete(metaPath);
        }
    }

    private static ThumbnailSelectionService CreateService(
        InMemoryChannelRepository channelRepository,
        InMemoryWorkflowExecutionRepository workflowRepository,
        LocalFileSystemAssetStorage storage,
        IEnumerable<IWorkflowStepHandler>? stepHandlers = null) =>
        new(
            workflowRepository,
            channelRepository,
            storage,
            stepHandlers ?? [],
            new FakeTimeProvider(DomainTestData.At(20)),
            NullLogger<ThumbnailSelectionService>.Instance);

    public void Dispose()
    {
        if (Directory.Exists(_storageRoot))
        {
            Directory.Delete(_storageRoot, recursive: true);
        }
    }
}
