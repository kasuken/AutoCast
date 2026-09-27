using AutoCast.Application.Media;
using AutoCast.Application.Workflow;
using AutoCast.Domain.Channels;
using AutoCast.Domain.Enums;
using AutoCast.Domain.Productions;
using AutoCast.Providers.Common;
using AutoCast.Providers.Video;
using AutoCast.Tests.Domain;
using AutoCast.Tests.Support.Fakes;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace AutoCast.Tests.Application;

public sealed class SubmitSceneRendersJobTests
{
    [Fact]
    public async Task RunAsync_WhenScenesExceedConcurrencyCap_SubmitsUpToCapAndReschedulesRemainder()
    {
        var (workflowRepository, production, render) = CreateFixture(sceneCount: 5);
        var generator = new FakeVideoGenerator();
        var mediaOptions = new MediaOptions { MaxConcurrentSceneSubmissionsPerProduction = 3 };
        var job = CreateJob(workflowRepository, generator, mediaOptions);

        var outcome = await job.RunAsync(DispatchMessage(production), CancellationToken.None);

        Assert.False(outcome.IsSuccess);
        Assert.Equal(ProviderFailureCategory.Transient, outcome.Failure!.Category);
        Assert.True(outcome.Failure.IsRetryable);
        Assert.Equal(3, render.Scenes.Count(scene => scene.Status == SceneRenderStatus.Submitted));
        Assert.Equal(2, render.Scenes.Count(scene => scene.Status == SceneRenderStatus.Pending));
        Assert.All(
            render.Scenes.Where(scene => scene.Status == SceneRenderStatus.Submitted),
            scene => Assert.NotNull(scene.RemoteJobId));
    }

    [Fact]
    public async Task RunAsync_WhenRetriedAfterAMidBatchFailure_NeverResubmitsAnAlreadyPersistedScene()
    {
        var (workflowRepository, production, render) = CreateFixture(sceneCount: 2);
        var generator = new SequencedVideoGenerator([SubmitOutcome.Succeed, SubmitOutcome.FailTransient]);
        var mediaOptions = new MediaOptions { MaxConcurrentSceneSubmissionsPerProduction = 3 };
        var job = CreateJob(workflowRepository, generator, mediaOptions);

        var firstOutcome = await job.RunAsync(DispatchMessage(production), CancellationToken.None);

        Assert.False(firstOutcome.IsSuccess);
        Assert.Equal(ProviderFailureCategory.Transient, firstOutcome.Failure!.Category);
        var firstScene = render.Scenes.OrderBy(scene => scene.Order).First();
        var secondScene = render.Scenes.OrderBy(scene => scene.Order).Skip(1).First();
        Assert.Equal(SceneRenderStatus.Submitted, firstScene.Status);
        Assert.Equal(SceneRenderStatus.Pending, secondScene.Status);
        var firstSceneJobId = firstScene.RemoteJobId;

        // Simulate a retry (e.g. after a crash) with the second scene now succeeding.
        generator.SetBehaviors([SubmitOutcome.Succeed]);
        var secondOutcome = await job.RunAsync(DispatchMessage(production), CancellationToken.None);

        Assert.True(secondOutcome.IsSuccess);
        // Two calls on the first pass (scene 1 succeeded, scene 2 failed) plus exactly one more on
        // retry for scene 2 - scene 1 is never resubmitted.
        Assert.Equal(3, generator.SubmitCallCount);
        Assert.Equal(firstSceneJobId, firstScene.RemoteJobId); // the first scene's job id was never replaced
        Assert.Equal(SceneRenderStatus.Submitted, secondScene.Status);
    }

    [Fact]
    public async Task RunAsync_WhenNoVideoRenderExists_FailsExplicitly()
    {
        var channel = DomainTestData.CreateChannel();
        var idea = channel.AddIdea(
            "Rainbows", "Explain refraction", "A familiar optical effect", "General audience", 600,
            ContentIdeaProvenance.Manual("editor"), DomainTestData.At(1));
        var production = channel.AcceptIdeaAndCreateProduction(idea.Id, DomainTestData.At(2));
        production.StartWorkflow(DomainTestData.At(4));
        production.StartWorkflowStep(
            production.WorkflowExecutions.Single().Id, MediaWorkflowStepKeys.SubmitSceneRenders, DomainTestData.At(5), null);
        var workflowRepository = new InMemoryWorkflowExecutionRepository(production);
        var job = CreateJob(workflowRepository, new FakeVideoGenerator(), new MediaOptions());

        var outcome = await job.RunAsync(DispatchMessage(production), CancellationToken.None);

        Assert.False(outcome.IsSuccess);
    }

    [Fact]
    public async Task RunAsync_WhenASceneExhaustedItsCostCap_FailsPermanentlyWithoutSubmittingAnything()
    {
        var (workflowRepository, production, render) = CreateFixture(sceneCount: 2);
        var generator = new FakeVideoGenerator();
        var mediaOptions = new MediaOptions { MaxAttemptsPerScene = 2 };
        var scene = render.Scenes.OrderBy(s => s.Order).First();
        for (var attempt = 0; attempt < mediaOptions.MaxAttemptsPerScene; attempt++)
        {
            production.SubmitSceneRender(render.Id, scene.Id, $"job-{attempt}", DomainTestData.At(10 + attempt));
            production.MarkSceneRenderFailed(render.Id, scene.Id, "render error", DomainTestData.At(11 + attempt));
        }

        var countingGenerator = new CountingVideoGenerator(generator);
        var job = CreateJob(workflowRepository, countingGenerator, mediaOptions);

        var outcome = await job.RunAsync(DispatchMessage(production), CancellationToken.None);

        Assert.False(outcome.IsSuccess);
        Assert.Equal(ProviderFailureCategory.Permanent, outcome.Failure!.Category);
        Assert.False(outcome.Failure.IsRetryable);
        Assert.Equal(0, countingGenerator.SubmitCallCount);
    }

    [Fact]
    public async Task RunAsync_WhenNoScenesAreEligible_SucceedsWithoutCallingProvider()
    {
        var (workflowRepository, production, render) = CreateFixture(sceneCount: 1);
        var scene = render.Scenes.Single();
        production.SubmitSceneRender(render.Id, scene.Id, "job-x", DomainTestData.At(10));
        var generator = new CountingVideoGenerator(new FakeVideoGenerator());
        var job = CreateJob(workflowRepository, generator, new MediaOptions());

        var outcome = await job.RunAsync(DispatchMessage(production), CancellationToken.None);

        Assert.True(outcome.IsSuccess);
        Assert.Equal(0, generator.SubmitCallCount);
    }

    private static (InMemoryWorkflowExecutionRepository WorkflowRepository, Production Production, VideoRender Render)
        CreateFixture(int sceneCount)
    {
        var channel = DomainTestData.CreateChannel();
        var idea = channel.AddIdea(
            "Rainbows", "Explain refraction", "A familiar optical effect", "General audience", 600,
            ContentIdeaProvenance.Manual("editor"), DomainTestData.At(1));
        var production = channel.AcceptIdeaAndCreateProduction(idea.Id, DomainTestData.At(2));

        var sections = Enumerable.Range(1, sceneCount)
            .Select(order => new ScriptSectionDraft(order, $"Section {order}", $"Narration {order}", $"Visual {order}"))
            .ToArray();
        var script = production.AddScript("Hook.", "Intro.", sections, "Conclusion.", "Subscribe.", DomainTestData.At(3));
        production.RecordScriptReview(script.Id, ReviewDisposition.Pass, "reviewer", [], DomainTestData.At(4));
        production.MarkScriptReady(script.Id, DomainTestData.At(5));

        var render = production.AddVideoRender("RunPod-Wan2.2", DomainTestData.At(6));
        for (var order = 1; order <= sceneCount; order++)
        {
            var section = script.Sections.Single(s => s.Order == order);
            production.AddSceneBrief(render.Id, script.Id, section.Id, order, 6, $"Prompt {order}", DomainTestData.At(7));
        }

        production.StartWorkflow(DomainTestData.At(8));
        production.StartWorkflowStep(
            production.WorkflowExecutions.Single().Id, MediaWorkflowStepKeys.SubmitSceneRenders, DomainTestData.At(9), null);

        var workflowRepository = new InMemoryWorkflowExecutionRepository(production);
        return (workflowRepository, production, render);
    }

    private static WorkflowStepDispatchMessage DispatchMessage(Production production)
    {
        var execution = production.WorkflowExecutions.Single();
        var step = execution.Steps
            .Where(candidate => candidate.Key == MediaWorkflowStepKeys.SubmitSceneRenders)
            .OrderByDescending(candidate => candidate.AttemptNumber)
            .First();
        return WorkflowStepDispatchMessage.Create(
            production.Id, execution.Id, step.Id, step.Key, step.AttemptNumber, null, DomainTestData.At(10));
    }

    private static SubmitSceneRendersJob CreateJob(
        InMemoryWorkflowExecutionRepository workflowRepository, IVideoGenerator generator, MediaOptions options) =>
        new(workflowRepository, generator, options, new FakeTimeProvider(DomainTestData.At(20)), NullLogger<SubmitSceneRendersJob>.Instance);

    private enum SubmitOutcome
    {
        Succeed,
        FailTransient
    }

    private sealed class CountingVideoGenerator(IVideoGenerator inner) : IVideoGenerator
    {
        public int SubmitCallCount { get; private set; }

        public Task<ProviderOutcome<VideoGenerationSubmission>> SubmitAsync(
            VideoGenerationRequest request, ProviderCallOptions options, CancellationToken cancellationToken)
        {
            SubmitCallCount++;
            return inner.SubmitAsync(request, options, cancellationToken);
        }

        public Task<ProviderOutcome<VideoGenerationStatusResult>> GetStatusAsync(
            string remoteJobId, ProviderCallOptions options, CancellationToken cancellationToken) =>
            inner.GetStatusAsync(remoteJobId, options, cancellationToken);
    }

    private sealed class SequencedVideoGenerator(IReadOnlyList<SubmitOutcome> behaviors) : IVideoGenerator
    {
        private IReadOnlyList<SubmitOutcome> _behaviors = behaviors;
        private int _index;

        public int SubmitCallCount { get; private set; }

        public void SetBehaviors(IReadOnlyList<SubmitOutcome> behaviors)
        {
            _behaviors = behaviors;
            _index = 0;
        }

        public Task<ProviderOutcome<VideoGenerationSubmission>> SubmitAsync(
            VideoGenerationRequest request, ProviderCallOptions options, CancellationToken cancellationToken)
        {
            SubmitCallCount++;
            var behavior = _behaviors[_index];
            _index++;
            return Task.FromResult(behavior switch
            {
                SubmitOutcome.Succeed => ProviderOutcome<VideoGenerationSubmission>.Success(
                    new VideoGenerationSubmission { RemoteJobId = Guid.NewGuid().ToString("N") }),
                _ => ProviderOutcome<VideoGenerationSubmission>.Failed(ProviderFailure.Create(
                    ProviderFailureCategory.Transient, "SequencedVideoGenerator", "Simulated ambiguous submission failure.",
                    options.CorrelationId, DateTimeOffset.UtcNow))
            });
        }

        public Task<ProviderOutcome<VideoGenerationStatusResult>> GetStatusAsync(
            string remoteJobId, ProviderCallOptions options, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }
}
