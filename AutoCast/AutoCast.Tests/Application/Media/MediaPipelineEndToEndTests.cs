using AutoCast.Application.Media;
using AutoCast.Application.Workflow;
using AutoCast.Domain.Channels;
using AutoCast.Domain.Enums;
using AutoCast.Domain.Productions;
using AutoCast.Infrastructure.Storage;
using AutoCast.Providers.Video;
using AutoCast.Tests.Domain;
using AutoCast.Tests.Support.Fakes;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace AutoCast.Tests.Application.Media;

/// <summary>
/// TASK-MEDIA-11: a full walk of the EPIC-MEDIA pipeline - narration, scene-brief derivation,
/// per-scene submission, polling to completion, ffmpeg-style assembly, and final-video validation -
/// using only fake providers and local-filesystem storage (no live GPU/credential/ffmpeg usage),
/// exercising every job introduced by this epic together against one shared <see cref="Production"/>.
/// </summary>
public sealed class MediaPipelineEndToEndTests : IDisposable
{
    private readonly string _storageRoot = Path.Combine(Path.GetTempPath(), "autocast-tests", Guid.NewGuid().ToString("N"));

    [Fact]
    public async Task FullPipeline_FromScriptReadyThroughValidatedVideo_CompletesEndToEnd()
    {
        var storage = new LocalFileSystemAssetStorage(_storageRoot);
        var voiceProvider = new FakeVoiceProvider();
        var videoGenerator = new FakeVideoGenerator();
        var assemblyProvider = new FakeVideoAssemblyProvider();
        var validationProvider = new FakeVideoValidationProvider();
        var mediaOptions = new MediaOptions();
        var timeProvider = new FakeTimeProvider(DomainTestData.At(100));

        var channel = DomainTestData.CreateChannel();
        var idea = channel.AddIdea(
            "Rainbows", "Explain refraction", "A familiar optical effect", "General audience", 600,
            ContentIdeaProvenance.Manual("editor"), DomainTestData.At(1));
        var production = channel.AcceptIdeaAndCreateProduction(idea.Id, DomainTestData.At(2));

        var script = production.AddScript(
            "A rainbow is not an object.",
            "Follow one beam of light.",
            [
                new ScriptSectionDraft(1, "Entering the droplet", "Light bends as it enters.", "Show refraction in a droplet."),
                new ScriptSectionDraft(2, "Separating colors", "Different wavelengths spread apart.", "Show a prism splitting light.")
            ],
            "That is how rainbows form.",
            "Subscribe for more explainers.",
            DomainTestData.At(3));
        production.RecordScriptReview(script.Id, ReviewDisposition.Pass, "reviewer", [], DomainTestData.At(4));
        production.MarkScriptReady(script.Id, DomainTestData.At(5));

        var channelRepository = new InMemoryChannelRepository();
        channelRepository.Seed(channel);
        var workflowRepository = new InMemoryWorkflowExecutionRepository(production);

        var clock = 100;
        void Advance()
        {
            clock += 10;
            timeProvider.SetUtcNow(DomainTestData.At(clock));
        }

        // --- Stage 1: narration ---
        Advance();
        production.StartWorkflow(DomainTestData.At(clock));
        var execution = production.WorkflowExecutions.Single();
        RunStep(production, execution, MediaWorkflowStepKeys.GenerateAudio, DomainTestData.At(clock));
        var audioJob = new GenerateAudioJob(
            workflowRepository, channelRepository, voiceProvider, storage, mediaOptions, timeProvider, NullLogger<GenerateAudioJob>.Instance);
        var audioOutcome = await audioJob.RunAsync(LatestDispatch(production, MediaWorkflowStepKeys.GenerateAudio), CancellationToken.None);
        Assert.True(audioOutcome.IsSuccess, audioOutcome.IsSuccess ? null : audioOutcome.Failure!.Message);
        Assert.Contains(production.Assets, a => a.Kind == ProductionAssetKind.Narration);

        // --- Stage 2: scene briefs ---
        Advance();
        RunStep(production, execution, MediaWorkflowStepKeys.GenerateSceneBriefs, DomainTestData.At(clock));
        var scenesJob = new GenerateSceneBriefsJob(
            workflowRepository, channelRepository, mediaOptions, timeProvider, NullLogger<GenerateSceneBriefsJob>.Instance);
        var scenesOutcome = await scenesJob.RunAsync(LatestDispatch(production, MediaWorkflowStepKeys.GenerateSceneBriefs), CancellationToken.None);
        Assert.True(scenesOutcome.IsSuccess, scenesOutcome.IsSuccess ? null : scenesOutcome.Failure!.Message);
        var render = production.VideoRenders.Single();
        Assert.Equal(2, render.Scenes.Count);

        // --- Stage 3: submit each scene's render ---
        Advance();
        RunStep(production, execution, MediaWorkflowStepKeys.SubmitSceneRenders, DomainTestData.At(clock));
        var submitJob = new SubmitSceneRendersJob(
            workflowRepository, videoGenerator, mediaOptions, timeProvider, NullLogger<SubmitSceneRendersJob>.Instance);
        var submitOutcome = await submitJob.RunAsync(LatestDispatch(production, MediaWorkflowStepKeys.SubmitSceneRenders), CancellationToken.None);
        Assert.True(submitOutcome.IsSuccess, submitOutcome.IsSuccess ? null : submitOutcome.Failure!.Message);
        Assert.All(render.Scenes, scene => Assert.Equal(SceneRenderStatus.Submitted, scene.Status));
        Assert.All(render.Scenes, scene => Assert.NotNull(scene.RemoteJobId));

        // --- Stage 4: poll to completion ---
        foreach (var scene in render.Scenes)
        {
            videoGenerator.ConfigureStatus(scene.RemoteJobId!, new VideoGenerationStatusResult
            {
                Status = VideoGenerationStatus.Completed,
                ClipContent = [1, 2, 3, 4],
                ContentType = "video/mp4"
            });
        }

        Advance();
        RunStep(production, execution, MediaWorkflowStepKeys.PollSceneRenders, DomainTestData.At(clock));
        var pollJob = new PollVideoStatusJob(
            workflowRepository, videoGenerator, storage, mediaOptions, timeProvider, NullLogger<PollVideoStatusJob>.Instance);
        var pollOutcome = await pollJob.RunAsync(LatestDispatch(production, MediaWorkflowStepKeys.PollSceneRenders), CancellationToken.None);
        Assert.True(pollOutcome.IsSuccess, pollOutcome.IsSuccess ? null : pollOutcome.Failure!.Message);
        Assert.All(render.Scenes, scene => Assert.Equal(SceneRenderStatus.Completed, scene.Status));
        Assert.All(render.Scenes, scene => Assert.NotNull(scene.ClipAssetId));

        // --- Stage 5: assemble ---
        Advance();
        RunStep(production, execution, MediaWorkflowStepKeys.AssembleVideo, DomainTestData.At(clock));
        var assembleJob = new AssembleVideoJob(
            workflowRepository, assemblyProvider, storage, timeProvider, NullLogger<AssembleVideoJob>.Instance);
        var assembleOutcome = await assembleJob.RunAsync(LatestDispatch(production, MediaWorkflowStepKeys.AssembleVideo), CancellationToken.None);
        Assert.True(assembleOutcome.IsSuccess, assembleOutcome.IsSuccess ? null : assembleOutcome.Failure!.Message);
        Assert.Contains(production.Assets, a => a.Kind == ProductionAssetKind.FinalVideo);
        Assert.Equal(VideoRenderStatus.Completed, render.Status);

        // --- Stage 6: validate ---
        Advance();
        RunStep(production, execution, MediaWorkflowStepKeys.ValidateVideo, DomainTestData.At(clock));
        var validateJob = new ValidateVideoJob(
            workflowRepository, channelRepository, validationProvider, new FakeApprovalGateEvaluator(), mediaOptions, timeProvider,
            NullLogger<ValidateVideoJob>.Instance);
        var validateOutcome = await validateJob.RunAsync(LatestDispatch(production, MediaWorkflowStepKeys.ValidateVideo), CancellationToken.None);
        Assert.True(validateOutcome.IsSuccess, validateOutcome.IsSuccess ? null : validateOutcome.Failure!.Message);
        Assert.Equal(true, render.LastValidationPassed);
        Assert.Empty(render.ValidationFindings);
    }

    private static void RunStep(Production production, WorkflowExecution execution, string stepKey, DateTimeOffset at) =>
        production.StartWorkflowStep(execution.Id, stepKey, at, null);

    private static WorkflowStepDispatchMessage LatestDispatch(Production production, string stepKey)
    {
        var execution = production.WorkflowExecutions.Single();
        var step = execution.Steps
            .Where(candidate => candidate.Key == stepKey)
            .OrderByDescending(candidate => candidate.AttemptNumber)
            .First();
        return WorkflowStepDispatchMessage.Create(
            production.Id, execution.Id, step.Id, step.Key, step.AttemptNumber, null, DomainTestData.At(50));
    }

    public void Dispose()
    {
        if (Directory.Exists(_storageRoot))
        {
            Directory.Delete(_storageRoot, recursive: true);
        }
    }
}
