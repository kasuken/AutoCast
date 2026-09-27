using AutoCast.Application.Media;
using AutoCast.Application.Workflow;
using AutoCast.Domain.Channels;
using AutoCast.Domain.Enums;
using AutoCast.Domain.Productions;
using AutoCast.Infrastructure.Storage;
using AutoCast.Providers.Assembly;
using AutoCast.Providers.Common;
using AutoCast.Providers.Storage;
using AutoCast.Tests.Domain;
using AutoCast.Tests.Support.Fakes;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace AutoCast.Tests.Application;

public sealed class AssembleVideoJobTests : IDisposable
{
    private readonly string _storageRoot = Path.Combine(Path.GetTempPath(), "autocast-tests", Guid.NewGuid().ToString("N"));

    [Fact]
    public async Task RunAsync_WhenAllScenesCompletedAndNarrationExists_AssemblesAndCompletesRender()
    {
        var (workflowRepository, production, render) = await CreateFixtureAsync(sceneCount: 2, allScenesCompleted: true);
        var provider = new FakeVideoAssemblyProvider();
        var job = CreateJob(workflowRepository, provider);

        var outcome = await job.RunAsync(DispatchMessage(production), CancellationToken.None);

        Assert.True(outcome.IsSuccess);
        var finalAsset = production.Assets.Single(a => a.Kind == ProductionAssetKind.FinalVideo);
        Assert.Equal(outcome.Value!.OutputAssetId, finalAsset.Id);
        Assert.Equal(VideoRenderStatus.Completed, render.Status);
        Assert.Equal(finalAsset.Id, render.OutputAssetId);
    }

    [Fact]
    public async Task RunAsync_WhenASceneClipIsMissing_FailsWithoutCallingProvider()
    {
        var (workflowRepository, production, _) = await CreateFixtureAsync(sceneCount: 2, allScenesCompleted: false);
        var provider = new CountingAssemblyProvider(new FakeVideoAssemblyProvider());
        var job = CreateJob(workflowRepository, provider);

        var outcome = await job.RunAsync(DispatchMessage(production), CancellationToken.None);

        Assert.False(outcome.IsSuccess);
        Assert.Equal(0, provider.CallCount);
        Assert.DoesNotContain(production.Assets, a => a.Kind == ProductionAssetKind.FinalVideo);
    }

    [Fact]
    public async Task RunAsync_WhenNarrationAssetIsMissing_FailsExplicitly()
    {
        var (workflowRepository, production, _) = await CreateFixtureAsync(sceneCount: 1, allScenesCompleted: true, includeNarration: false);
        var provider = new CountingAssemblyProvider(new FakeVideoAssemblyProvider());
        var job = CreateJob(workflowRepository, provider);

        var outcome = await job.RunAsync(DispatchMessage(production), CancellationToken.None);

        Assert.False(outcome.IsSuccess);
        Assert.Equal(0, provider.CallCount);
    }

    [Fact]
    public async Task RunAsync_WhenCancelledMidAssembly_PropagatesCancellation()
    {
        var (workflowRepository, production, _) = await CreateFixtureAsync(sceneCount: 1, allScenesCompleted: true);
        var provider = new FakeVideoAssemblyProvider();
        provider.Behavior.Delay = TimeSpan.FromSeconds(5);
        var job = CreateJob(workflowRepository, provider);
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => job.RunAsync(DispatchMessage(production), cts.Token));
    }

    [Fact]
    public async Task RunAsync_WhenRetriedAfterSuccess_ReusesExistingFinalVideoWithoutReassembling()
    {
        var (workflowRepository, production, render) = await CreateFixtureAsync(sceneCount: 1, allScenesCompleted: true);
        var provider = new CountingAssemblyProvider(new FakeVideoAssemblyProvider());
        var job = CreateJob(workflowRepository, provider);
        await job.RunAsync(DispatchMessage(production), CancellationToken.None);
        Assert.Equal(1, provider.CallCount);

        var outcome = await job.RunAsync(DispatchMessage(production), CancellationToken.None);

        Assert.True(outcome.IsSuccess);
        Assert.Equal(1, provider.CallCount); // never called again
        Assert.Single(production.Assets, a => a.Kind == ProductionAssetKind.FinalVideo);
    }

    private async Task<(InMemoryWorkflowExecutionRepository WorkflowRepository, Production Production, VideoRender Render)> CreateFixtureAsync(
        int sceneCount, bool allScenesCompleted, bool includeNarration = true)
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

        var storage = new LocalFileSystemAssetStorage(_storageRoot);
        var options = ProviderCallOptions.Create(TimeSpan.FromSeconds(5));

        if (includeNarration)
        {
            using var narrationStream = new MemoryStream([1, 2, 3]);
            var narrationUpload = await storage.UploadAsync(
                new AssetUploadRequest { CanonicalPath = "narration.mp3", Content = narrationStream, MediaType = "audio/mpeg" },
                options,
                CancellationToken.None);
            production.AddAsset(
                ProductionAssetKind.Narration, "narration.mp3", "audio/mpeg", narrationUpload.Value!.SizeBytes,
                narrationUpload.Value.Sha256Checksum, null, script.VersionNumber, null, null, DomainTestData.At(6));
        }

        var render = production.AddVideoRender("RunPod-Wan2.2", DomainTestData.At(7));
        var clock = 8;
        for (var order = 1; order <= sceneCount; order++)
        {
            var section = script.Sections.Single(s => s.Order == order);
            var scene = production.AddSceneBrief(render.Id, script.Id, section.Id, order, 6, $"Prompt {order}", DomainTestData.At(clock++));

            if (allScenesCompleted)
            {
                using var clipStream = new MemoryStream([(byte)order]);
                var clipPath = $"scenes/{scene.Id:D}.mp4";
                var clipUpload = await storage.UploadAsync(
                    new AssetUploadRequest { CanonicalPath = clipPath, Content = clipStream, MediaType = "video/mp4" },
                    options,
                    CancellationToken.None);
                var clipAsset = production.AddAsset(
                    ProductionAssetKind.SceneClip, clipPath, "video/mp4", clipUpload.Value!.SizeBytes,
                    clipUpload.Value.Sha256Checksum, null, render.VersionNumber, null, scene.Id, DomainTestData.At(clock++));
                production.AttachSceneClip(render.Id, scene.Id, clipAsset.Id, DomainTestData.At(clock++));
            }
        }

        production.StartWorkflow(DomainTestData.At(clock++));
        production.StartWorkflowStep(
            production.WorkflowExecutions.Single().Id, MediaWorkflowStepKeys.AssembleVideo, DomainTestData.At(clock++), null);

        var workflowRepository = new InMemoryWorkflowExecutionRepository(production);
        return (workflowRepository, production, render);
    }

    private static WorkflowStepDispatchMessage DispatchMessage(Production production)
    {
        var execution = production.WorkflowExecutions.Single();
        var step = execution.Steps
            .Where(candidate => candidate.Key == MediaWorkflowStepKeys.AssembleVideo)
            .OrderByDescending(candidate => candidate.AttemptNumber)
            .First();
        return WorkflowStepDispatchMessage.Create(
            production.Id, execution.Id, step.Id, step.Key, step.AttemptNumber, null, DomainTestData.At(13));
    }

    private AssembleVideoJob CreateJob(InMemoryWorkflowExecutionRepository workflowRepository, IVideoAssemblyProvider provider) =>
        new(
            workflowRepository,
            provider,
            new LocalFileSystemAssetStorage(_storageRoot),
            new FakeTimeProvider(DomainTestData.At(20)),
            NullLogger<AssembleVideoJob>.Instance);

    public void Dispose()
    {
        if (Directory.Exists(_storageRoot))
        {
            Directory.Delete(_storageRoot, recursive: true);
        }
    }

    private sealed class CountingAssemblyProvider(IVideoAssemblyProvider inner) : IVideoAssemblyProvider
    {
        public int CallCount { get; private set; }

        public Task<ProviderOutcome<VideoAssemblyResult>> AssembleAsync(
            VideoAssemblyRequest request, ProviderCallOptions options, CancellationToken cancellationToken)
        {
            CallCount++;
            return inner.AssembleAsync(request, options, cancellationToken);
        }
    }
}
