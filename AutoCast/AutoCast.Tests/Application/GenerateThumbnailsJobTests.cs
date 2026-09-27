using AutoCast.Application.Metadata;
using AutoCast.Application.Workflow;
using AutoCast.Domain.Channels;
using AutoCast.Domain.Enums;
using AutoCast.Domain.Productions;
using AutoCast.Infrastructure.Storage;
using AutoCast.Providers.Common;
using AutoCast.Tests.Domain;
using AutoCast.Tests.Support.Fakes;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace AutoCast.Tests.Application;

public sealed class GenerateThumbnailsJobTests : IDisposable
{
    private readonly string _storageRoot = Path.Combine(Path.GetTempPath(), "autocast-tests", Guid.NewGuid().ToString("N"));

    [Fact]
    public async Task RunAsync_WithMultipleCandidates_PersistsThumbnailVersionAndReadyCandidates()
    {
        var (channelRepository, workflowRepository, production) = CreateFixture();
        var provider = new FakeThumbnailProvider();
        var storage = new LocalFileSystemAssetStorage(_storageRoot);
        var job = CreateJob(channelRepository, workflowRepository, provider, storage);

        var outcome = await job.RunAsync(DispatchMessage(production), CancellationToken.None);

        Assert.True(outcome.IsSuccess);
        var thumbnail = Assert.Single(production.Thumbnails);
        Assert.Equal(1, thumbnail.VersionNumber);
        Assert.Equal(3, thumbnail.Candidates.Count);
        Assert.All(thumbnail.Candidates, candidate => Assert.Equal(ThumbnailCandidateStatus.Ready, candidate.Status));
        Assert.Equal(3, production.Assets.Count(asset => asset.Kind == ProductionAssetKind.Thumbnail));
    }

    [Fact]
    public async Task RunAsync_WhenRunTwice_CreatesANewThumbnailVersionEachTime()
    {
        var (channelRepository, workflowRepository, production) = CreateFixture();
        var provider = new FakeThumbnailProvider();
        var storage = new LocalFileSystemAssetStorage(_storageRoot);
        var job = CreateJob(channelRepository, workflowRepository, provider, storage);

        await job.RunAsync(DispatchMessage(production), CancellationToken.None);
        var second = await job.RunAsync(DispatchMessage(production), CancellationToken.None);

        Assert.True(second.IsSuccess);
        Assert.Equal(2, production.Thumbnails.Count);
        Assert.Equal([1, 2], production.Thumbnails.Select(t => t.VersionNumber).OrderBy(v => v));
        Assert.Equal(6, production.Assets.Count(asset => asset.Kind == ProductionAssetKind.Thumbnail));
    }

    [Fact]
    public async Task RunAsync_WhenProviderFails_ReturnsFailurePassthroughAndPersistsNoThumbnail()
    {
        var (channelRepository, workflowRepository, production) = CreateFixture();
        var provider = new FakeThumbnailProvider();
        provider.Behavior.Mode = FakeProviderBehaviorMode.Fail;
        provider.Behavior.FailureCategory = ProviderFailureCategory.Transient;
        var storage = new LocalFileSystemAssetStorage(_storageRoot);
        var job = CreateJob(channelRepository, workflowRepository, provider, storage);

        var outcome = await job.RunAsync(DispatchMessage(production), CancellationToken.None);

        Assert.False(outcome.IsSuccess);
        Assert.Equal(ProviderFailureCategory.Transient, outcome.Failure!.Category);
        Assert.Empty(production.Thumbnails);
    }

    [Fact]
    public async Task RunAsync_WhenProviderReturnsNoCandidates_FailsExplicitly()
    {
        var (channelRepository, workflowRepository, production) = CreateFixture();
        var provider = new ZeroCandidateThumbnailProvider();
        var storage = new LocalFileSystemAssetStorage(_storageRoot);
        var job = CreateJob(channelRepository, workflowRepository, provider, storage);

        var outcome = await job.RunAsync(DispatchMessage(production), CancellationToken.None);

        Assert.False(outcome.IsSuccess);
        Assert.Empty(production.Thumbnails);
    }

    [Fact]
    public async Task RunAsync_WhenNoReadyScriptExists_FailsWithoutCallingProvider()
    {
        var channel = DomainTestData.CreateChannel();
        var idea = channel.AddIdea(
            "Rainbows", "Explain refraction", "A familiar optical effect", "General audience", 600,
            ContentIdeaProvenance.Manual("editor"), DomainTestData.At(1));
        var production = channel.AcceptIdeaAndCreateProduction(idea.Id, DomainTestData.At(2));
        production.StartWorkflow(DomainTestData.At(4));
        production.StartWorkflowStep(
            production.WorkflowExecutions.Single().Id, MetadataWorkflowStepKeys.GenerateThumbnails, DomainTestData.At(5), null);
        var channelRepository = new InMemoryChannelRepository();
        channelRepository.Seed(channel);
        var workflowRepository = new InMemoryWorkflowExecutionRepository(production);
        var provider = new FakeThumbnailProvider();
        var storage = new LocalFileSystemAssetStorage(_storageRoot);
        var job = CreateJob(channelRepository, workflowRepository, provider, storage);

        var outcome = await job.RunAsync(DispatchMessage(production), CancellationToken.None);

        Assert.False(outcome.IsSuccess);
        Assert.Empty(production.Thumbnails);
    }

    private static (InMemoryChannelRepository ChannelRepository, InMemoryWorkflowExecutionRepository WorkflowRepository, Production Production)
        CreateFixture()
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
        return (channelRepository, workflowRepository, production);
    }

    private static WorkflowStepDispatchMessage DispatchMessage(Production production)
    {
        var execution = production.WorkflowExecutions.Single();
        var step = execution.Steps
            .Where(candidate => candidate.Key == MetadataWorkflowStepKeys.GenerateThumbnails)
            .OrderByDescending(candidate => candidate.AttemptNumber)
            .First();
        return WorkflowStepDispatchMessage.Create(
            production.Id, execution.Id, step.Id, step.Key, step.AttemptNumber, null, DomainTestData.At(8));
    }

    private static GenerateThumbnailsJob CreateJob(
        InMemoryChannelRepository channelRepository,
        InMemoryWorkflowExecutionRepository workflowRepository,
        AutoCast.Providers.Image.IThumbnailProvider provider,
        LocalFileSystemAssetStorage storage) =>
        new(
            workflowRepository,
            channelRepository,
            provider,
            storage,
            new MetadataOptions { ThumbnailCandidateCount = 3 },
            new FakeTimeProvider(DomainTestData.At(10)),
            NullLogger<GenerateThumbnailsJob>.Instance);

    public void Dispose()
    {
        if (Directory.Exists(_storageRoot))
        {
            Directory.Delete(_storageRoot, recursive: true);
        }
    }

    private sealed class ZeroCandidateThumbnailProvider : AutoCast.Providers.Image.IThumbnailProvider
    {
        public Task<ProviderOutcome<AutoCast.Providers.Image.ThumbnailGenerationResult>> GenerateThumbnailAsync(
            AutoCast.Providers.Image.ThumbnailGenerationRequest request,
            ProviderCallOptions options,
            CancellationToken cancellationToken) =>
            Task.FromResult(ProviderOutcome<AutoCast.Providers.Image.ThumbnailGenerationResult>.Success(
                new AutoCast.Providers.Image.ThumbnailGenerationResult { Candidates = [] }));
    }
}
