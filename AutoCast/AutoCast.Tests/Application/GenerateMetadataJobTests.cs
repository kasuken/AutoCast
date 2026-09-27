using AutoCast.Application.Metadata;
using AutoCast.Application.Storage;
using AutoCast.Application.Workflow;
using AutoCast.Domain.Artifacts;
using AutoCast.Domain.Channels;
using AutoCast.Domain.Enums;
using AutoCast.Domain.Productions;
using AutoCast.Infrastructure.Storage;
using AutoCast.Providers.Common;
using AutoCast.Providers.Llm;
using AutoCast.Tests.Domain;
using AutoCast.Tests.Support.Fakes;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace AutoCast.Tests.Application;

public sealed class GenerateMetadataJobTests : IDisposable
{
    private readonly string _storageRoot = Path.Combine(Path.GetTempPath(), "autocast-tests", Guid.NewGuid().ToString("N"));

    [Fact]
    public async Task RunAsync_WithValidArtifact_PersistsMetadataVersionWithSelectedTitleAndCanonicalJson()
    {
        var (channelRepository, workflowRepository, production) = CreateFixture();
        var provider = new FakeLlmProvider();
        var storage = CreateArtifactStorage();
        var job = CreateJob(channelRepository, workflowRepository, provider, storage);

        var outcome = await job.RunAsync(DispatchMessage(production), CancellationToken.None);

        Assert.True(outcome.IsSuccess);
        var metadata = Assert.Single(production.PublicationMetadataVersions);
        Assert.Equal(1, metadata.VersionNumber);
        Assert.Equal(2, metadata.TitleCandidates.Count);
        Assert.NotNull(metadata.SelectedTitleCandidateId);
        Assert.Contains(metadata.SelectedTitleCandidateId!.Value, metadata.TitleCandidates.Select(c => c.Id));
        Assert.Single(production.Assets, a => a.Kind == ProductionAssetKind.PublicationMetadata);

        var readOutcome = await storage.ReadAsync<PublicationMetadataArtifact>(
            production.Assets.Single(a => a.Kind == ProductionAssetKind.PublicationMetadata).Uri,
            production.Assets.Single(a => a.Kind == ProductionAssetKind.PublicationMetadata).Sha256Checksum,
            ProviderCallOptions.Create(TimeSpan.FromSeconds(5)),
            CancellationToken.None);
        Assert.True(readOutcome.IsSuccess);
        Assert.Equal(metadata.SelectedTitleCandidateId, readOutcome.Value!.SelectedTitleCandidateId);
    }

    [Fact]
    public async Task RunAsync_WhenRunTwice_CreatesANewMetadataVersionEachTime()
    {
        var (channelRepository, workflowRepository, production) = CreateFixture();
        var provider = new FakeLlmProvider();
        var storage = CreateArtifactStorage();
        var job = CreateJob(channelRepository, workflowRepository, provider, storage);

        await job.RunAsync(DispatchMessage(production), CancellationToken.None);
        var second = await job.RunAsync(DispatchMessage(production), CancellationToken.None);

        Assert.True(second.IsSuccess);
        Assert.Equal(2, production.PublicationMetadataVersions.Count);
        Assert.Equal([1, 2], production.PublicationMetadataVersions.Select(m => m.VersionNumber).OrderBy(v => v));
    }

    [Fact]
    public async Task RunAsync_WhenProviderReturnsMissingRequiredFields_FailsExplicitly()
    {
        var (channelRepository, workflowRepository, production) = CreateFixture();
        var provider = new InvalidMetadataLlmProvider();
        var storage = CreateArtifactStorage();
        var job = CreateJob(channelRepository, workflowRepository, provider, storage);

        var outcome = await job.RunAsync(DispatchMessage(production), CancellationToken.None);

        Assert.False(outcome.IsSuccess);
        Assert.Empty(production.PublicationMetadataVersions);
    }

    [Fact]
    public async Task RunAsync_WhenProviderReturnsOversizeDescription_FailsExplicitly()
    {
        var (channelRepository, workflowRepository, production) = CreateFixture();
        var provider = new OversizeMetadataLlmProvider();
        var storage = CreateArtifactStorage();
        var job = CreateJob(channelRepository, workflowRepository, provider, storage);

        var outcome = await job.RunAsync(DispatchMessage(production), CancellationToken.None);

        Assert.False(outcome.IsSuccess);
        Assert.Empty(production.PublicationMetadataVersions);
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
            production.WorkflowExecutions.Single().Id, MetadataWorkflowStepKeys.GenerateMetadata, DomainTestData.At(5), null);
        var channelRepository = new InMemoryChannelRepository();
        channelRepository.Seed(channel);
        var workflowRepository = new InMemoryWorkflowExecutionRepository(production);
        var provider = new FakeLlmProvider();
        var storage = CreateArtifactStorage();
        var job = CreateJob(channelRepository, workflowRepository, provider, storage);

        var outcome = await job.RunAsync(DispatchMessage(production), CancellationToken.None);

        Assert.False(outcome.IsSuccess);
        Assert.Empty(production.PublicationMetadataVersions);
    }

    private ArtifactStorageService CreateArtifactStorage() => new(new LocalFileSystemAssetStorage(_storageRoot));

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
            production.WorkflowExecutions.Single().Id, MetadataWorkflowStepKeys.GenerateMetadata, DomainTestData.At(7), null);

        var channelRepository = new InMemoryChannelRepository();
        channelRepository.Seed(channel);
        var workflowRepository = new InMemoryWorkflowExecutionRepository(production);
        return (channelRepository, workflowRepository, production);
    }

    private static WorkflowStepDispatchMessage DispatchMessage(Production production)
    {
        var execution = production.WorkflowExecutions.Single();
        var step = execution.Steps
            .Where(candidate => candidate.Key == MetadataWorkflowStepKeys.GenerateMetadata)
            .OrderByDescending(candidate => candidate.AttemptNumber)
            .First();
        return WorkflowStepDispatchMessage.Create(
            production.Id, execution.Id, step.Id, step.Key, step.AttemptNumber, null, DomainTestData.At(8));
    }

    private static GenerateMetadataJob CreateJob(
        InMemoryChannelRepository channelRepository,
        InMemoryWorkflowExecutionRepository workflowRepository,
        ILLMProvider provider,
        IArtifactStorage storage) =>
        new(
            workflowRepository,
            channelRepository,
            provider,
            storage,
            new MetadataOptions { TitleCandidateCount = 2 },
            new FakeTimeProvider(DomainTestData.At(10)),
            NullLogger<GenerateMetadataJob>.Instance);

    public void Dispose()
    {
        if (Directory.Exists(_storageRoot))
        {
            Directory.Delete(_storageRoot, recursive: true);
        }
    }

    private sealed class InvalidMetadataLlmProvider : ILLMProvider
    {
        public Task<ProviderOutcome<TopicArtifact>> GenerateTopicAsync(
            TopicGenerationRequest request, ProviderCallOptions options, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<ProviderOutcome<ScriptArtifact>> GenerateScriptAsync(
            ScriptGenerationRequest request, ProviderCallOptions options, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<ProviderOutcome<ScriptReviewArtifact>> ReviewScriptAsync(
            ScriptReviewRequest request, ProviderCallOptions options, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<ProviderOutcome<PublicationMetadataArtifact>> GenerateMetadataAsync(
            MetadataGenerationRequest request, ProviderCallOptions options, CancellationToken cancellationToken) =>
            Task.FromResult(ProviderOutcome<PublicationMetadataArtifact>.Success(new PublicationMetadataArtifact
            {
                SchemaVersion = 1,
                VersionNumber = request.VersionNumber,
                TitleCandidates = [], // Invalid: at least one title candidate is required.
                SelectedTitleCandidateId = Guid.Empty,
                Description = "A description.",
                Tags = [],
                Hashtags = [],
                ThumbnailPrompt = "Prompt.",
                ShortDescription = "Short.",
                GeneratedAtUtc = DateTimeOffset.UtcNow
            }));
    }

    private sealed class OversizeMetadataLlmProvider : ILLMProvider
    {
        public Task<ProviderOutcome<TopicArtifact>> GenerateTopicAsync(
            TopicGenerationRequest request, ProviderCallOptions options, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<ProviderOutcome<ScriptArtifact>> GenerateScriptAsync(
            ScriptGenerationRequest request, ProviderCallOptions options, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<ProviderOutcome<ScriptReviewArtifact>> ReviewScriptAsync(
            ScriptReviewRequest request, ProviderCallOptions options, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<ProviderOutcome<PublicationMetadataArtifact>> GenerateMetadataAsync(
            MetadataGenerationRequest request, ProviderCallOptions options, CancellationToken cancellationToken)
        {
            var candidateId = Guid.NewGuid();
            return Task.FromResult(ProviderOutcome<PublicationMetadataArtifact>.Success(new PublicationMetadataArtifact
            {
                SchemaVersion = 1,
                VersionNumber = request.VersionNumber,
                TitleCandidates = [new TitleCandidateArtifact { Id = candidateId, Title = "Title", Style = "style" }],
                SelectedTitleCandidateId = candidateId,
                Description = new string('a', 5001), // Invalid: exceeds the 5000-char limit.
                Tags = [],
                Hashtags = [],
                ThumbnailPrompt = "Prompt.",
                ShortDescription = "Short.",
                GeneratedAtUtc = DateTimeOffset.UtcNow
            }));
        }
    }
}
