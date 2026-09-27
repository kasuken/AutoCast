using AutoCast.Application.Media;
using AutoCast.Application.Workflow;
using AutoCast.Domain.Channels;
using AutoCast.Domain.Enums;
using AutoCast.Domain.Productions;
using AutoCast.Tests.Domain;
using AutoCast.Tests.Support.Fakes;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace AutoCast.Tests.Application;

public sealed class GenerateSceneBriefsJobTests
{
    [Fact]
    public async Task RunAsync_WhenScriptIsReady_CreatesOneSceneBriefPerSectionCappedAtSixSeconds()
    {
        var (channelRepository, workflowRepository, production, script) = CreateFixture(sectionCount: 3);
        var job = CreateJob(channelRepository, workflowRepository);

        var outcome = await job.RunAsync(DispatchMessage(production), CancellationToken.None);

        Assert.True(outcome.IsSuccess);
        var render = Assert.Single(production.VideoRenders);
        Assert.Equal(1, render.VersionNumber);
        Assert.Equal(3, render.Scenes.Count);
        Assert.Equal([1, 2, 3], render.Scenes.Select(scene => scene.Order).OrderBy(order => order));
        Assert.All(render.Scenes, scene => Assert.InRange(scene.DurationSeconds, 1, 6));
        Assert.All(render.Scenes, scene => Assert.Equal(script.Id, scene.ScriptId));
    }

    [Fact]
    public async Task RunAsync_WhenCalledAgainForSameScriptVersion_DoesNotDuplicateScenes()
    {
        var (channelRepository, workflowRepository, production, _) = CreateFixture(sectionCount: 2);
        var job = CreateJob(channelRepository, workflowRepository);
        await job.RunAsync(DispatchMessage(production), CancellationToken.None);

        var outcome = await job.RunAsync(DispatchMessage(production), CancellationToken.None);

        Assert.True(outcome.IsSuccess);
        var render = Assert.Single(production.VideoRenders);
        Assert.Equal(2, render.Scenes.Count);
    }

    [Fact]
    public async Task RunAsync_WhenScriptRevisedAfterFirstRender_CreatesANewVideoRenderVersion()
    {
        var (channelRepository, workflowRepository, production, _) = CreateFixture(sectionCount: 2);
        var timeProvider = new FakeTimeProvider(DomainTestData.At(10));
        var job = new GenerateSceneBriefsJob(
            workflowRepository, channelRepository, new MediaOptions(), timeProvider, NullLogger<GenerateSceneBriefsJob>.Instance);
        await job.RunAsync(DispatchMessage(production), CancellationToken.None);

        var newScript = production.AddScript(
            "New hook.",
            "New intro.",
            [
                new ScriptSectionDraft(1, "Section A", "Narration A", "Visual A"),
                new ScriptSectionDraft(2, "Section B", "Narration B", "Visual B"),
                new ScriptSectionDraft(3, "Section C", "Narration C", "Visual C")
            ],
            "New conclusion.",
            "Subscribe.",
            DomainTestData.At(30));
        production.RecordScriptReview(newScript.Id, ReviewDisposition.Pass, "reviewer", [], DomainTestData.At(31));
        production.MarkScriptReady(newScript.Id, DomainTestData.At(32));
        timeProvider.SetUtcNow(DomainTestData.At(40));

        var outcome = await job.RunAsync(DispatchMessage(production), CancellationToken.None);

        Assert.True(outcome.IsSuccess, outcome.IsSuccess ? null : outcome.Failure!.Message);
        Assert.Equal(2, production.VideoRenders.Count);
        var newRender = production.VideoRenders.Single(render => render.VersionNumber == 2);
        Assert.Equal(3, newRender.Scenes.Count);
        Assert.All(newRender.Scenes, scene => Assert.Equal(newScript.Id, scene.ScriptId));
    }

    [Fact]
    public async Task RunAsync_WhenNoReadyScriptExists_FailsExplicitly()
    {
        var channel = DomainTestData.CreateChannel();
        var idea = channel.AddIdea(
            "Rainbows", "Explain refraction", "A familiar optical effect", "General audience", 600,
            ContentIdeaProvenance.Manual("editor"), DomainTestData.At(1));
        var production = channel.AcceptIdeaAndCreateProduction(idea.Id, DomainTestData.At(2));
        production.StartWorkflow(DomainTestData.At(4));
        production.StartWorkflowStep(
            production.WorkflowExecutions.Single().Id, MediaWorkflowStepKeys.GenerateSceneBriefs, DomainTestData.At(5), null);
        var channelRepository = new InMemoryChannelRepository();
        channelRepository.Seed(channel);
        var workflowRepository = new InMemoryWorkflowExecutionRepository(production);
        var job = CreateJob(channelRepository, workflowRepository);

        var outcome = await job.RunAsync(DispatchMessage(production), CancellationToken.None);

        Assert.False(outcome.IsSuccess);
        Assert.Empty(production.VideoRenders);
    }

    private static (InMemoryChannelRepository ChannelRepository, InMemoryWorkflowExecutionRepository WorkflowRepository, Production Production, Script Script)
        CreateFixture(int sectionCount)
    {
        var channel = DomainTestData.CreateChannel();
        var idea = channel.AddIdea(
            "Rainbows", "Explain refraction", "A familiar optical effect", "General audience", 600,
            ContentIdeaProvenance.Manual("editor"), DomainTestData.At(1));
        var production = channel.AcceptIdeaAndCreateProduction(idea.Id, DomainTestData.At(2));

        var sections = Enumerable.Range(1, sectionCount)
            .Select(order => new ScriptSectionDraft(order, $"Section {order}", $"Narration {order}", $"Visual {order}"))
            .ToArray();
        var script = production.AddScript("Hook.", "Intro.", sections, "Conclusion.", "Subscribe.", DomainTestData.At(3));
        production.RecordScriptReview(script.Id, ReviewDisposition.Pass, "reviewer", [], DomainTestData.At(4));
        production.MarkScriptReady(script.Id, DomainTestData.At(5));

        production.StartWorkflow(DomainTestData.At(6));
        production.StartWorkflowStep(
            production.WorkflowExecutions.Single().Id, MediaWorkflowStepKeys.GenerateSceneBriefs, DomainTestData.At(7), null);

        var channelRepository = new InMemoryChannelRepository();
        channelRepository.Seed(channel);
        var workflowRepository = new InMemoryWorkflowExecutionRepository(production);
        return (channelRepository, workflowRepository, production, script);
    }

    private static WorkflowStepDispatchMessage DispatchMessage(Production production)
    {
        var execution = production.WorkflowExecutions.Single();
        var step = execution.Steps
            .Where(candidate => candidate.Key == MediaWorkflowStepKeys.GenerateSceneBriefs)
            .OrderByDescending(candidate => candidate.AttemptNumber)
            .First();
        return WorkflowStepDispatchMessage.Create(
            production.Id, execution.Id, step.Id, step.Key, step.AttemptNumber, null, DomainTestData.At(8));
    }

    private static GenerateSceneBriefsJob CreateJob(
        InMemoryChannelRepository channelRepository, InMemoryWorkflowExecutionRepository workflowRepository) =>
        new(
            workflowRepository,
            channelRepository,
            new MediaOptions(),
            new FakeTimeProvider(DomainTestData.At(10)),
            NullLogger<GenerateSceneBriefsJob>.Instance);
}
