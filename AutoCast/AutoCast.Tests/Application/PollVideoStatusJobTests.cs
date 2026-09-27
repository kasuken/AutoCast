using AutoCast.Application.Media;
using AutoCast.Application.Workflow;
using AutoCast.Domain.Channels;
using AutoCast.Domain.Enums;
using AutoCast.Domain.Productions;
using AutoCast.Infrastructure.Storage;
using AutoCast.Providers.Common;
using AutoCast.Providers.Video;
using AutoCast.Tests.Domain;
using AutoCast.Tests.Support.Fakes;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace AutoCast.Tests.Application;

public sealed class PollVideoStatusJobTests : IDisposable
{
    private readonly string _storageRoot = Path.Combine(Path.GetTempPath(), "autocast-tests", Guid.NewGuid().ToString("N"));

    [Fact]
    public async Task RunAsync_WhenSceneStillQueued_ReschedulesWithoutChangingStatus()
    {
        var (workflowRepository, production, render, scenes) = CreateFixture(sceneCount: 1, submitAll: true);
        var generator = new FakeVideoGenerator();
        generator.ConfigureStatus(scenes[0].RemoteJobId!, new VideoGenerationStatusResult { Status = VideoGenerationStatus.Queued });
        var job = CreateJob(workflowRepository, generator);

        var outcome = await job.RunAsync(DispatchMessage(production), CancellationToken.None);

        Assert.False(outcome.IsSuccess);
        Assert.Equal(ProviderFailureCategory.Transient, outcome.Failure!.Category);
        Assert.Equal(SceneRenderStatus.Submitted, scenes[0].Status);
    }

    [Fact]
    public async Task RunAsync_WhenSceneIsRunning_MarksItRunningAndReschedules()
    {
        var (workflowRepository, production, render, scenes) = CreateFixture(sceneCount: 1, submitAll: true);
        var generator = new FakeVideoGenerator();
        generator.ConfigureStatus(scenes[0].RemoteJobId!, new VideoGenerationStatusResult { Status = VideoGenerationStatus.Running });
        var job = CreateJob(workflowRepository, generator);

        var outcome = await job.RunAsync(DispatchMessage(production), CancellationToken.None);

        Assert.False(outcome.IsSuccess);
        Assert.Equal(SceneRenderStatus.Running, scenes[0].Status);
    }

    [Fact]
    public async Task RunAsync_WhenSceneCompletes_DownloadsAndAttachesClipAndMarksCompleted()
    {
        var (workflowRepository, production, render, scenes) = CreateFixture(sceneCount: 1, submitAll: true);
        var generator = new FakeVideoGenerator();
        generator.ConfigureStatus(scenes[0].RemoteJobId!, new VideoGenerationStatusResult
        {
            Status = VideoGenerationStatus.Completed,
            ClipContent = [1, 2, 3, 4],
            ContentType = "video/mp4"
        });
        var job = CreateJob(workflowRepository, generator);

        var outcome = await job.RunAsync(DispatchMessage(production), CancellationToken.None);

        Assert.True(outcome.IsSuccess);
        Assert.Equal(SceneRenderStatus.Completed, scenes[0].Status);
        Assert.NotNull(scenes[0].ClipAssetId);
        var asset = production.Assets.Single(a => a.Id == scenes[0].ClipAssetId);
        Assert.Equal(ProductionAssetKind.SceneClip, asset.Kind);
        Assert.Equal(scenes[0].Id, asset.SceneId);
    }

    [Fact]
    public async Task RunAsync_WhenCompletedContentIsEmpty_MarksSceneFailedRatherThanAccepted()
    {
        var (workflowRepository, production, render, scenes) = CreateFixture(sceneCount: 1, submitAll: true);
        var generator = new FakeVideoGenerator();
        generator.ConfigureStatus(scenes[0].RemoteJobId!, new VideoGenerationStatusResult
        {
            Status = VideoGenerationStatus.Completed,
            ClipContent = [],
            ContentType = "video/mp4"
        });
        var job = CreateJob(workflowRepository, generator);

        var outcome = await job.RunAsync(DispatchMessage(production), CancellationToken.None);

        Assert.True(outcome.IsSuccess);
        Assert.Equal(SceneRenderStatus.Failed, scenes[0].Status);
        Assert.Null(scenes[0].ClipAssetId);
        Assert.Empty(production.Assets);
    }

    [Fact]
    public async Task RunAsync_WhenCompletedContentTypeIsNotVideo_MarksSceneFailed()
    {
        var (workflowRepository, production, render, scenes) = CreateFixture(sceneCount: 1, submitAll: true);
        var generator = new FakeVideoGenerator();
        generator.ConfigureStatus(scenes[0].RemoteJobId!, new VideoGenerationStatusResult
        {
            Status = VideoGenerationStatus.Completed,
            ClipContent = [1, 2, 3],
            ContentType = "text/html"
        });
        var job = CreateJob(workflowRepository, generator);

        await job.RunAsync(DispatchMessage(production), CancellationToken.None);

        Assert.Equal(SceneRenderStatus.Failed, scenes[0].Status);
    }

    [Fact]
    public async Task RunAsync_WhenSceneReportsFailed_MarksSceneFailedWithReason()
    {
        var (workflowRepository, production, render, scenes) = CreateFixture(sceneCount: 1, submitAll: true);
        var generator = new FakeVideoGenerator();
        generator.ConfigureStatus(scenes[0].RemoteJobId!, new VideoGenerationStatusResult
        {
            Status = VideoGenerationStatus.Failed,
            FailureReason = "Out of memory"
        });
        var job = CreateJob(workflowRepository, generator);

        var outcome = await job.RunAsync(DispatchMessage(production), CancellationToken.None);

        Assert.True(outcome.IsSuccess);
        Assert.Equal(SceneRenderStatus.Failed, scenes[0].Status);
        Assert.Equal("Out of memory", scenes[0].FailureReason);
    }

    [Fact]
    public async Task RunAsync_WhenSceneExceedsStalledTimeout_MarksFailedWithoutCallingProvider()
    {
        var (workflowRepository, production, render, scenes) = CreateFixture(sceneCount: 1, submitAll: true);
        var generator = new FakeVideoGenerator();
        var mediaOptions = new MediaOptions { StalledRenderTimeout = TimeSpan.FromMinutes(20) };
        var timeProvider = new FakeTimeProvider(DomainTestData.At(20).AddMinutes(21));
        var job = new PollVideoStatusJob(
            workflowRepository, generator, new LocalFileSystemAssetStorage(_storageRoot),
            mediaOptions, timeProvider, NullLogger<PollVideoStatusJob>.Instance);

        var outcome = await job.RunAsync(DispatchMessage(production), CancellationToken.None);

        Assert.True(outcome.IsSuccess);
        Assert.Equal(SceneRenderStatus.Failed, scenes[0].Status);
        Assert.Contains("timed out", scenes[0].FailureReason, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task RunAsync_WhenPollingIsRateLimited_ReturnsRateLimitedFailurePassthrough()
    {
        var (workflowRepository, production, render, scenes) = CreateFixture(sceneCount: 1, submitAll: true);
        var generator = new FakeVideoGenerator();
        generator.ConfigureStatusBehavior(scenes[0].RemoteJobId!, new FakeProviderBehavior
        {
            Mode = FakeProviderBehaviorMode.Fail,
            FailureCategory = ProviderFailureCategory.RateLimited
        });
        var job = CreateJob(workflowRepository, generator);

        var outcome = await job.RunAsync(DispatchMessage(production), CancellationToken.None);

        Assert.False(outcome.IsSuccess);
        Assert.Equal(ProviderFailureCategory.RateLimited, outcome.Failure!.Category);
        // The scene's own status is left untouched by a transient polling failure.
        Assert.Equal(SceneRenderStatus.Submitted, scenes[0].Status);
    }

    [Fact]
    public async Task RunAsync_WhenCancelled_PropagatesCancellationWithoutPartialSideEffects()
    {
        var (workflowRepository, production, render, scenes) = CreateFixture(sceneCount: 1, submitAll: true);
        var generator = new FakeVideoGenerator();
        generator.ConfigureStatusBehavior(scenes[0].RemoteJobId!, new FakeProviderBehavior { Delay = TimeSpan.FromSeconds(5) });
        var job = CreateJob(workflowRepository, generator);
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => job.RunAsync(DispatchMessage(production), cts.Token));
        Assert.Equal(SceneRenderStatus.Submitted, scenes[0].Status);
    }

    [Fact]
    public async Task RunAsync_WhenRestartedWhileStillActive_PollingAgainCausesNoDuplicateSideEffects()
    {
        var (workflowRepository, production, render, scenes) = CreateFixture(sceneCount: 1, submitAll: true);
        var generator = new FakeVideoGenerator();
        generator.ConfigureStatus(scenes[0].RemoteJobId!, new VideoGenerationStatusResult { Status = VideoGenerationStatus.Running });
        var job = CreateJob(workflowRepository, generator);

        await job.RunAsync(DispatchMessage(production), CancellationToken.None);
        var outcome = await job.RunAsync(DispatchMessage(production), CancellationToken.None);

        Assert.False(outcome.IsSuccess); // still rescheduling, still just one scene, still Running
        Assert.Equal(SceneRenderStatus.Running, scenes[0].Status);
    }

    [Fact]
    public async Task RunAsync_WithAPartialRender_RetainsAlreadyCompletedClipsWhileOthersStillRender()
    {
        var (workflowRepository, production, render, scenes) = CreateFixture(sceneCount: 2, submitAll: true);
        var storage = new LocalFileSystemAssetStorage(_storageRoot);
        var generator = new FakeVideoGenerator();
        generator.ConfigureStatus(scenes[0].RemoteJobId!, new VideoGenerationStatusResult
        {
            Status = VideoGenerationStatus.Completed,
            ClipContent = [9, 9, 9],
            ContentType = "video/mp4"
        });
        generator.ConfigureStatus(scenes[1].RemoteJobId!, new VideoGenerationStatusResult { Status = VideoGenerationStatus.Running });
        var job = new PollVideoStatusJob(
            workflowRepository, generator, storage, new MediaOptions(), new FakeTimeProvider(DomainTestData.At(20)),
            NullLogger<PollVideoStatusJob>.Instance);

        await job.RunAsync(DispatchMessage(production), CancellationToken.None);

        Assert.Equal(SceneRenderStatus.Completed, scenes[0].Status);
        Assert.NotNull(scenes[0].ClipAssetId);
        Assert.Equal(SceneRenderStatus.Running, scenes[1].Status);
        Assert.Single(production.Assets); // only the completed scene produced an asset
    }

    private (InMemoryWorkflowExecutionRepository WorkflowRepository, Production Production, VideoRender Render, IReadOnlyList<SceneBrief> Scenes)
        CreateFixture(int sceneCount, bool submitAll)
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
        var scenes = new List<SceneBrief>();
        for (var order = 1; order <= sceneCount; order++)
        {
            var section = script.Sections.Single(s => s.Order == order);
            var scene = production.AddSceneBrief(render.Id, script.Id, section.Id, order, 6, $"Prompt {order}", DomainTestData.At(7));
            scenes.Add(scene);
        }

        if (submitAll)
        {
            foreach (var scene in scenes)
            {
                production.SubmitSceneRender(render.Id, scene.Id, $"job-{scene.Order}", DomainTestData.At(8));
            }
        }

        production.StartWorkflow(DomainTestData.At(9));
        production.StartWorkflowStep(
            production.WorkflowExecutions.Single().Id, MediaWorkflowStepKeys.PollSceneRenders, DomainTestData.At(10), null);

        var workflowRepository = new InMemoryWorkflowExecutionRepository(production);
        return (workflowRepository, production, render, scenes);
    }

    private static WorkflowStepDispatchMessage DispatchMessage(Production production)
    {
        var execution = production.WorkflowExecutions.Single();
        var step = execution.Steps
            .Where(candidate => candidate.Key == MediaWorkflowStepKeys.PollSceneRenders)
            .OrderByDescending(candidate => candidate.AttemptNumber)
            .First();
        return WorkflowStepDispatchMessage.Create(
            production.Id, execution.Id, step.Id, step.Key, step.AttemptNumber, null, DomainTestData.At(11));
    }

    private PollVideoStatusJob CreateJob(InMemoryWorkflowExecutionRepository workflowRepository, FakeVideoGenerator generator) =>
        new(
            workflowRepository,
            generator,
            new LocalFileSystemAssetStorage(_storageRoot),
            new MediaOptions(),
            new FakeTimeProvider(DomainTestData.At(20)),
            NullLogger<PollVideoStatusJob>.Instance);

    public void Dispose()
    {
        if (Directory.Exists(_storageRoot))
        {
            Directory.Delete(_storageRoot, recursive: true);
        }
    }
}
