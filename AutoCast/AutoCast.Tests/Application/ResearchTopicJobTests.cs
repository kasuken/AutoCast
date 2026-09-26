using AutoCast.Application.Content;
using AutoCast.Application.Workflow;
using AutoCast.Domain.Artifacts;
using AutoCast.Domain.Channels;
using AutoCast.Domain.Enums;
using AutoCast.Domain.Productions;
using AutoCast.Providers.Common;
using AutoCast.Providers.Llm;
using AutoCast.Tests.Domain;
using AutoCast.Tests.Support.Fakes;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace AutoCast.Tests.Application;

public sealed class ResearchTopicJobTests
{
    [Fact]
    public async Task RunAsync_WhenProviderSucceeds_PersistsReadyResearchDocument()
    {
        var (channelRepository, workflowRepository, production) = CreateFixture();
        var provider = new FakeResearchProvider();
        var job = CreateJob(channelRepository, workflowRepository, provider, out var timeProvider);

        var message = DispatchMessage(production);
        var outcome = await job.RunAsync(message, CancellationToken.None);

        Assert.True(outcome.IsSuccess);
        var document = Assert.Single(production.ResearchDocuments);
        Assert.Equal(ResearchDocumentStatus.Ready, document.Status);
        Assert.Equal(1, document.VersionNumber);
        Assert.NotEmpty(document.Sources);
        Assert.NotEmpty(document.Claims);
        Assert.NotEmpty(document.CounterargumentTexts);
        _ = timeProvider;
    }

    [Fact]
    public async Task RunAsync_WhenProviderFails_ReturnsFailureAndPersistsNothing()
    {
        var (channelRepository, workflowRepository, production) = CreateFixture();
        var provider = new FakeResearchProvider();
        provider.Behavior.Mode = FakeProviderBehaviorMode.Fail;
        provider.Behavior.FailureCategory = ProviderFailureCategory.RateLimited;
        var job = CreateJob(channelRepository, workflowRepository, provider, out _);

        var outcome = await job.RunAsync(DispatchMessage(production), CancellationToken.None);

        Assert.False(outcome.IsSuccess);
        Assert.Equal(ProviderFailureCategory.RateLimited, outcome.Failure!.Category);
        Assert.Empty(production.ResearchDocuments);
    }

    [Fact]
    public async Task RunAsync_WhenProviderReturnsMalformedPayload_FailsWithValidationCategory()
    {
        var (channelRepository, workflowRepository, production) = CreateFixture();
        var provider = new FakeResearchProvider();
        provider.Behavior.Mode = FakeProviderBehaviorMode.ThrowInvalidPayload;
        var job = CreateJob(channelRepository, workflowRepository, provider, out _);

        var outcome = await job.RunAsync(DispatchMessage(production), CancellationToken.None);

        Assert.False(outcome.IsSuccess);
        Assert.Equal(ProviderFailureCategory.Validation, outcome.Failure!.Category);
        Assert.Empty(production.ResearchDocuments);
    }

    [Fact]
    public async Task RunAsync_WhenArtifactOmitsCounterarguments_FailsWithoutPartialWrite()
    {
        var (channelRepository, workflowRepository, production) = CreateFixture();
        var provider = new StubResearchProvider(counterarguments: []);
        var job = CreateJob(channelRepository, workflowRepository, provider, out _);

        var outcome = await job.RunAsync(DispatchMessage(production), CancellationToken.None);

        Assert.False(outcome.IsSuccess);
        Assert.Equal(ProviderFailureCategory.Validation, outcome.Failure!.Category);
        Assert.Empty(production.ResearchDocuments);
    }

    [Fact]
    public async Task RunAsync_WhenSourceHasNoEvidence_FailsWithoutPartialWrite()
    {
        var (channelRepository, workflowRepository, production) = CreateFixture();
        var provider = new StubResearchProvider(sourceHasEvidence: false);
        var job = CreateJob(channelRepository, workflowRepository, provider, out _);

        var outcome = await job.RunAsync(DispatchMessage(production), CancellationToken.None);

        Assert.False(outcome.IsSuccess);
        Assert.Empty(production.ResearchDocuments);
    }

    [Fact]
    public async Task RunAsync_WhenWorkflowExecutionUnknown_Throws()
    {
        var (channelRepository, workflowRepository, production) = CreateFixture();
        var provider = new FakeResearchProvider();
        var job = CreateJob(channelRepository, workflowRepository, provider, out _);

        var bogus = WorkflowStepDispatchMessage.Create(
            production.Id, Guid.NewGuid(), Guid.NewGuid(), ContentWorkflowStepKeys.ResearchTopic, 1, null, DomainTestData.At(20));

        await Assert.ThrowsAsync<WorkflowStepDispatchException>(() => job.RunAsync(bogus, CancellationToken.None));
    }

    private static (InMemoryChannelRepository ChannelRepository, InMemoryWorkflowExecutionRepository WorkflowRepository, Production Production) CreateFixture()
    {
        var channel = DomainTestData.CreateChannel();
        var idea = channel.AddIdea(
            "Rainbows",
            "Explain refraction",
            "A familiar optical effect",
            "General audience",
            600,
            ContentIdeaProvenance.Manual("editor"),
            DomainTestData.At(1));
        var production = channel.AcceptIdeaAndCreateProduction(idea.Id, DomainTestData.At(2));
        production.StartWorkflow(DomainTestData.At(3));
        production.StartWorkflowStep(
            production.WorkflowExecutions.Single().Id, ContentWorkflowStepKeys.ResearchTopic, DomainTestData.At(4), null);

        var channelRepository = new InMemoryChannelRepository();
        channelRepository.Seed(channel);
        var workflowRepository = new InMemoryWorkflowExecutionRepository(production);
        return (channelRepository, workflowRepository, production);
    }

    private static WorkflowStepDispatchMessage DispatchMessage(Production production)
    {
        var execution = production.WorkflowExecutions.Single();
        var step = execution.Steps.Single(candidate => candidate.Key == ContentWorkflowStepKeys.ResearchTopic);
        return WorkflowStepDispatchMessage.Create(
            production.Id, execution.Id, step.Id, step.Key, step.AttemptNumber, null, DomainTestData.At(5));
    }

    private static ResearchTopicJob CreateJob(
        InMemoryChannelRepository channelRepository,
        InMemoryWorkflowExecutionRepository workflowRepository,
        IResearchProvider provider,
        out FakeTimeProvider timeProvider)
    {
        timeProvider = new FakeTimeProvider(DomainTestData.At(10));
        return new ResearchTopicJob(
            workflowRepository, channelRepository, provider, timeProvider, NullLogger<ResearchTopicJob>.Instance);
    }

    private sealed class StubResearchProvider(bool sourceHasEvidence = true, IReadOnlyList<string>? counterarguments = null)
        : IResearchProvider
    {
        public Task<ProviderOutcome<ResearchArtifact>> ResearchTopicAsync(
            ResearchRequest request, ProviderCallOptions options, CancellationToken cancellationToken)
        {
            var sourceId = Guid.NewGuid();
            var artifact = ResearchArtifact.Create(
                request.VersionNumber,
                "Stub summary",
                DateTimeOffset.UtcNow,
                [
                    new ResearchSourceArtifact
                    {
                        Id = sourceId,
                        Url = "https://example.test/stub",
                        Title = "Stub source",
                        Publisher = "Stub publisher",
                        RetrievedAtUtc = DateTimeOffset.UtcNow,
                        Facts = sourceHasEvidence ? ["A fact."] : [],
                        Statistics = [],
                        Quotes = []
                    }
                ],
                [
                    new ResearchClaimArtifact { Id = Guid.NewGuid(), Text = "A claim.", SourceIds = [sourceId] }
                ],
                counterarguments ?? ["A counterargument."]);
            return Task.FromResult(ProviderOutcome<ResearchArtifact>.Success(artifact));
        }
    }
}
