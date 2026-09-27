using AutoCast.Application.Content;
using AutoCast.Application.Workflow;
using AutoCast.Domain.Channels;
using AutoCast.Domain.Productions;
using AutoCast.Providers.Common;
using AutoCast.Tests.Domain;
using AutoCast.Tests.Support.Fakes;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace AutoCast.Tests.Application;

public sealed class GenerateScriptJobTests
{
    [Fact]
    public async Task RunAsync_WhenResearchIsReady_PersistsFirstScriptVersion()
    {
        var (channelRepository, workflowRepository, production) = CreateFixture(markResearchReady: true);
        var provider = new FakeLlmProvider();
        var job = CreateJob(channelRepository, workflowRepository, provider);

        var outcome = await job.RunAsync(DispatchMessage(production), CancellationToken.None);

        Assert.True(outcome.IsSuccess);
        var script = Assert.Single(production.Scripts);
        Assert.Equal(1, script.VersionNumber);
        Assert.NotEmpty(script.Sections);
    }

    [Fact]
    public async Task RunAsync_WhenCalledAgain_AddsAdditiveNewVersionWithoutRemovingThePrior()
    {
        var (channelRepository, workflowRepository, production) = CreateFixture(markResearchReady: true);
        var provider = new FakeLlmProvider();
        var timeProvider = new FakeTimeProvider(DomainTestData.At(10));
        var job = new GenerateScriptJob(
            workflowRepository, channelRepository, provider, timeProvider, NullLogger<GenerateScriptJob>.Instance);

        var firstMessage = DispatchMessage(production);
        await job.RunAsync(firstMessage, CancellationToken.None);
        var firstExecution = production.WorkflowExecutions.Single();
        // Simulate what WorkflowStepExecutor does after a successful stage effect: complete the
        // step this handler ran for. A second script version's generation is a fresh workflow
        // execution rather than a retry of the same step key.
        production.CompleteWorkflowStep(firstExecution.Id, firstMessage.WorkflowStepId, null, DomainTestData.At(19));
        var secondExecution = production.StartWorkflow(DomainTestData.At(20));
        var secondStep = production.StartWorkflowStep(
            secondExecution.Id, ContentWorkflowStepKeys.GenerateScript, DomainTestData.At(21), null);
        var secondMessage = WorkflowStepDispatchMessage.Create(
            production.Id, secondExecution.Id, secondStep.Id, secondStep.Key, secondStep.AttemptNumber, null, DomainTestData.At(22));
        timeProvider.SetUtcNow(DomainTestData.At(23));
        var outcome = await job.RunAsync(secondMessage, CancellationToken.None);

        Assert.True(outcome.IsSuccess);
        Assert.Equal(2, production.Scripts.Count);
        Assert.Equal([1, 2], production.Scripts.Select(script => script.VersionNumber).OrderBy(v => v));
    }

    [Fact]
    public async Task RunAsync_WhenNoReadyResearchExists_FailsWithoutCallingProvider()
    {
        var (channelRepository, workflowRepository, production) = CreateFixture(markResearchReady: false);
        var provider = new FakeLlmProvider();
        var job = CreateJob(channelRepository, workflowRepository, provider);

        var outcome = await job.RunAsync(DispatchMessage(production), CancellationToken.None);

        Assert.False(outcome.IsSuccess);
        Assert.Empty(production.Scripts);
    }

    [Fact]
    public async Task RunAsync_WhenProviderFails_ReturnsFailurePassthrough()
    {
        var (channelRepository, workflowRepository, production) = CreateFixture(markResearchReady: true);
        var provider = new FakeLlmProvider();
        provider.ScriptBehavior.Mode = FakeProviderBehaviorMode.Fail;
        provider.ScriptBehavior.FailureCategory = ProviderFailureCategory.Transient;
        var job = CreateJob(channelRepository, workflowRepository, provider);

        var outcome = await job.RunAsync(DispatchMessage(production), CancellationToken.None);

        Assert.False(outcome.IsSuccess);
        Assert.Equal(ProviderFailureCategory.Transient, outcome.Failure!.Category);
        Assert.Empty(production.Scripts);
    }

    [Fact]
    public async Task RunAsync_WhenProviderReturnsMalformedPayload_FailsWithValidationCategory()
    {
        var (channelRepository, workflowRepository, production) = CreateFixture(markResearchReady: true);
        var provider = new FakeLlmProvider();
        provider.ScriptBehavior.Mode = FakeProviderBehaviorMode.ThrowInvalidPayload;
        var job = CreateJob(channelRepository, workflowRepository, provider);

        var outcome = await job.RunAsync(DispatchMessage(production), CancellationToken.None);

        Assert.False(outcome.IsSuccess);
        Assert.Equal(ProviderFailureCategory.Validation, outcome.Failure!.Category);
        Assert.Empty(production.Scripts);
    }

    private static (InMemoryChannelRepository ChannelRepository, InMemoryWorkflowExecutionRepository WorkflowRepository, Production Production)
        CreateFixture(bool markResearchReady)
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

        if (markResearchReady)
        {
            var research = production.AddResearchDocument("Summary", DomainTestData.At(3));
            var source = production.AddResearchSource(
                research.Id, "https://example.test/a", "Title", "Publisher", null, null,
                ["A fact."], [], [], DomainTestData.At(3));
            production.AddResearchClaim(research.Id, "A claim.", [source.Id], DomainTestData.At(3));
            production.AddResearchCounterargument(research.Id, "A counterargument.", DomainTestData.At(3));
            production.MarkResearchReady(research.Id, DomainTestData.At(3));
        }

        production.StartWorkflow(DomainTestData.At(4));
        production.StartWorkflowStep(
            production.WorkflowExecutions.Single().Id, ContentWorkflowStepKeys.GenerateScript, DomainTestData.At(5), null);

        var channelRepository = new InMemoryChannelRepository();
        channelRepository.Seed(channel);
        var workflowRepository = new InMemoryWorkflowExecutionRepository(production);
        return (channelRepository, workflowRepository, production);
    }

    private static WorkflowStepDispatchMessage DispatchMessage(Production production, int attemptOffset = 0)
    {
        var execution = production.WorkflowExecutions.Single();
        var step = execution.Steps
            .Where(candidate => candidate.Key == ContentWorkflowStepKeys.GenerateScript)
            .OrderByDescending(candidate => candidate.AttemptNumber)
            .First();
        return WorkflowStepDispatchMessage.Create(
            production.Id, execution.Id, step.Id, step.Key, step.AttemptNumber, null, DomainTestData.At(6 + attemptOffset));
    }

    private static GenerateScriptJob CreateJob(
        InMemoryChannelRepository channelRepository,
        InMemoryWorkflowExecutionRepository workflowRepository,
        FakeLlmProvider provider) =>
        new(workflowRepository, channelRepository, provider, new FakeTimeProvider(DomainTestData.At(10)), NullLogger<GenerateScriptJob>.Instance);
}
