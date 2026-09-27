using AutoCast.Application.Media;
using AutoCast.Application.Workflow;
using AutoCast.Domain.Channels;
using AutoCast.Domain.Enums;
using AutoCast.Domain.Productions;
using AutoCast.Providers.Assembly;
using AutoCast.Providers.Common;
using AutoCast.Tests.Domain;
using AutoCast.Tests.Support.Fakes;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace AutoCast.Tests.Application;

public sealed class ValidateVideoJobTests
{
    // Hook="Hook." Intro="Intro." Section narration="Narration 1." Conclusion="Conclusion."
    // CallToAction="Subscribe." => 1+1+2+1+1 = 6 words / 2.5 wps = 2.4s, ceiling => 3s expected.
    private const int ExpectedDurationSeconds = 3;

    [Fact]
    public async Task RunAsync_WhenWithinToleranceAndValid_PassesAndRecordsNoFindings()
    {
        var (channelRepository, workflowRepository, production, render) = CreateFixture();
        var provider = new FakeVideoValidationProvider();
        provider.Behavior.Mode = FakeProviderBehaviorMode.Succeed;
        var job = CreateJob(channelRepository, workflowRepository, provider);

        var outcome = await job.RunAsync(DispatchMessage(production), CancellationToken.None);

        Assert.True(outcome.IsSuccess);
        Assert.Equal(true, render.LastValidationPassed);
        Assert.Empty(render.ValidationFindings);
        Assert.Equal(ExpectedDurationSeconds, render.ActualDurationSeconds);
    }

    [Fact]
    public async Task RunAsync_WhenDurationIsOutsideTolerance_FailsAndRecordsDurationFinding()
    {
        var (channelRepository, workflowRepository, production, render) = CreateFixture();
        var provider = new ScriptedVideoValidationProvider(new VideoValidationResult
        {
            IsValid = true,
            Findings = [],
            ActualDuration = TimeSpan.FromSeconds(30), // way outside +/-10% of 3s
            HasAudio = true,
            Codec = "h264"
        });
        var job = CreateJob(channelRepository, workflowRepository, provider);

        var outcome = await job.RunAsync(DispatchMessage(production), CancellationToken.None);

        Assert.False(outcome.IsSuccess);
        Assert.Equal(false, render.LastValidationPassed);
        Assert.Contains(render.ValidationFindings, f => f.Kind == VideoValidationFindingKind.DurationOutOfTolerance);
    }

    [Fact]
    public async Task RunAsync_WhenVideoIsSilent_FailsAndRecordsNoAudioFinding()
    {
        var (channelRepository, workflowRepository, production, render) = CreateFixture();
        var provider = new ScriptedVideoValidationProvider(new VideoValidationResult
        {
            IsValid = true,
            Findings = [],
            ActualDuration = TimeSpan.FromSeconds(ExpectedDurationSeconds),
            HasAudio = false,
            Codec = "h264"
        });
        var job = CreateJob(channelRepository, workflowRepository, provider);

        var outcome = await job.RunAsync(DispatchMessage(production), CancellationToken.None);

        Assert.False(outcome.IsSuccess);
        Assert.Contains(render.ValidationFindings, f => f.Kind == VideoValidationFindingKind.NoAudio);
    }

    [Fact]
    public async Task RunAsync_WhenVideoIsCorrupt_FailsAndRecordsProviderFinding()
    {
        var (channelRepository, workflowRepository, production, render) = CreateFixture();
        var provider = new ScriptedVideoValidationProvider(new VideoValidationResult
        {
            IsValid = false,
            Findings = ["ffprobe could not decode the video: moov atom not found"]
        });
        var job = CreateJob(channelRepository, workflowRepository, provider);

        var outcome = await job.RunAsync(DispatchMessage(production), CancellationToken.None);

        Assert.False(outcome.IsSuccess);
        Assert.Equal(false, render.LastValidationPassed);
        Assert.Contains(
            render.ValidationFindings,
            f => f.Kind == VideoValidationFindingKind.Other && f.Message.Contains("moov atom", StringComparison.Ordinal));
    }

    [Fact]
    public async Task RunAsync_WhenVideoIsTruncated_FailsAndRecordsProviderFinding()
    {
        var (channelRepository, workflowRepository, production, render) = CreateFixture();
        var provider = new ScriptedVideoValidationProvider(new VideoValidationResult
        {
            IsValid = false,
            Findings = ["The video ends before the last expected scene."],
            ActualDuration = TimeSpan.FromSeconds(1)
        });
        var job = CreateJob(channelRepository, workflowRepository, provider);

        await job.RunAsync(DispatchMessage(production), CancellationToken.None);

        Assert.False(render.LastValidationPassed);
        Assert.Contains(render.ValidationFindings, f => f.Message.Contains("ends before", StringComparison.Ordinal));
    }

    [Fact]
    public async Task RunAsync_WhenCodecIsIncompatible_FailsAndRecordsProviderFinding()
    {
        var (channelRepository, workflowRepository, production, render) = CreateFixture();
        var provider = new ScriptedVideoValidationProvider(new VideoValidationResult
        {
            IsValid = false,
            Findings = ["Unsupported codec 'mpeg2video'."],
            ActualDuration = TimeSpan.FromSeconds(ExpectedDurationSeconds),
            HasAudio = true,
            Codec = "mpeg2video"
        });
        var job = CreateJob(channelRepository, workflowRepository, provider);

        await job.RunAsync(DispatchMessage(production), CancellationToken.None);

        Assert.False(render.LastValidationPassed);
        Assert.Contains(render.ValidationFindings, f => f.Message.Contains("Unsupported codec", StringComparison.Ordinal));
    }

    [Fact]
    public async Task RunAsync_WhenRetriedAfterFailure_ReplacesPriorFindingsRatherThanAccumulating()
    {
        var (channelRepository, workflowRepository, production, render) = CreateFixture();
        var failingProvider = new ScriptedVideoValidationProvider(new VideoValidationResult
        {
            IsValid = false,
            Findings = ["first failure"]
        });
        var job = CreateJob(channelRepository, workflowRepository, failingProvider);
        await job.RunAsync(DispatchMessage(production), CancellationToken.None);
        Assert.Single(render.ValidationFindings);

        var passingProvider = new ScriptedVideoValidationProvider(new VideoValidationResult
        {
            IsValid = true,
            Findings = [],
            ActualDuration = TimeSpan.FromSeconds(ExpectedDurationSeconds),
            HasAudio = true
        });
        var secondJob = CreateJob(channelRepository, workflowRepository, passingProvider);
        var outcome = await secondJob.RunAsync(DispatchMessage(production), CancellationToken.None);

        Assert.True(outcome.IsSuccess);
        Assert.Empty(render.ValidationFindings);
        Assert.Equal(true, render.LastValidationPassed);
    }

    [Fact]
    public async Task RunAsync_WhenVideoGateRequiresApproval_PausesTheStepInsteadOfCompletingIt()
    {
        var (channelRepository, workflowRepository, production, render) = CreateFixture();
        var provider = new FakeVideoValidationProvider();
        provider.Behavior.Mode = FakeProviderBehaviorMode.Succeed;
        var approvalGateEvaluator = new FakeApprovalGateEvaluator().RequireApprovalFor(ApprovalGate.Video);
        var job = new ValidateVideoJob(
            workflowRepository, channelRepository, provider, approvalGateEvaluator, new MediaOptions(),
            new FakeTimeProvider(DomainTestData.At(20)), NullLogger<ValidateVideoJob>.Instance);

        var outcome = await job.RunAsync(DispatchMessage(production), CancellationToken.None);

        Assert.True(outcome.IsSuccess);
        Assert.True(outcome.Value!.PausedForApproval);
        Assert.Equal(true, render.LastValidationPassed);
        Assert.Equal(ProductionState.WaitingForApproval, production.State);
        var approval = Assert.Single(production.Approvals);
        Assert.Equal(ApprovalGate.Video, approval.Gate);
        Assert.Equal(render.VersionNumber, approval.ArtifactVersion);
        var step = production.WorkflowExecutions.Single().Steps
            .Where(candidate => candidate.Key == MediaWorkflowStepKeys.ValidateVideo)
            .OrderByDescending(candidate => candidate.AttemptNumber)
            .First();
        Assert.Equal(WorkflowStepStatus.WaitingForApproval, step.Status);
    }

    private static (InMemoryChannelRepository ChannelRepository, InMemoryWorkflowExecutionRepository WorkflowRepository, Production Production, VideoRender Render) CreateFixture()
    {
        var channel = DomainTestData.CreateChannel();
        var idea = channel.AddIdea(
            "Rainbows", "Explain refraction", "A familiar optical effect", "General audience", 600,
            ContentIdeaProvenance.Manual("editor"), DomainTestData.At(1));
        var production = channel.AcceptIdeaAndCreateProduction(idea.Id, DomainTestData.At(2));

        var script = production.AddScript(
            "Hook.", "Intro.", [new ScriptSectionDraft(1, "Section", "Narration 1.", "Visual.")],
            "Conclusion.", "Subscribe.", DomainTestData.At(3));
        production.RecordScriptReview(script.Id, ReviewDisposition.Pass, "reviewer", [], DomainTestData.At(4));
        production.MarkScriptReady(script.Id, DomainTestData.At(5));

        var render = production.AddVideoRender("RunPod-Wan2.2", DomainTestData.At(6));
        var section = script.Sections.Single();
        var scene = production.AddSceneBrief(render.Id, script.Id, section.Id, 1, 6, "Prompt", DomainTestData.At(7));
        var clipAsset = production.AddAsset(
            ProductionAssetKind.SceneClip, $"scenes/{scene.Id:D}.mp4", "video/mp4", 10, new string('a', 64),
            null, render.VersionNumber, null, scene.Id, DomainTestData.At(8));
        production.AttachSceneClip(render.Id, scene.Id, clipAsset.Id, DomainTestData.At(9));

        var finalVideoAsset = production.AddAsset(
            ProductionAssetKind.FinalVideo, "video.mp4", "video/mp4", 100, new string('b', 64),
            null, render.VersionNumber, null, null, DomainTestData.At(10));
        production.CompleteVideoRender(render.Id, finalVideoAsset.Id, DomainTestData.At(11));

        production.StartWorkflow(DomainTestData.At(12));
        production.StartWorkflowStep(
            production.WorkflowExecutions.Single().Id, MediaWorkflowStepKeys.ValidateVideo, DomainTestData.At(13), null);

        var channelRepository = new InMemoryChannelRepository();
        channelRepository.Seed(channel);
        var workflowRepository = new InMemoryWorkflowExecutionRepository(production);
        return (channelRepository, workflowRepository, production, render);
    }

    private static WorkflowStepDispatchMessage DispatchMessage(Production production)
    {
        var execution = production.WorkflowExecutions.Single();
        var step = execution.Steps
            .Where(candidate => candidate.Key == MediaWorkflowStepKeys.ValidateVideo)
            .OrderByDescending(candidate => candidate.AttemptNumber)
            .First();
        return WorkflowStepDispatchMessage.Create(
            production.Id, execution.Id, step.Id, step.Key, step.AttemptNumber, null, DomainTestData.At(14));
    }

    private static ValidateVideoJob CreateJob(
        InMemoryChannelRepository channelRepository, InMemoryWorkflowExecutionRepository workflowRepository, IVideoValidationProvider provider) =>
        new(
            workflowRepository, channelRepository, provider, new FakeApprovalGateEvaluator(), new MediaOptions(),
            new FakeTimeProvider(DomainTestData.At(20)), NullLogger<ValidateVideoJob>.Instance);

    private sealed class ScriptedVideoValidationProvider(VideoValidationResult result) : IVideoValidationProvider
    {
        public Task<ProviderOutcome<VideoValidationResult>> ValidateAsync(
            VideoValidationRequest request, ProviderCallOptions options, CancellationToken cancellationToken) =>
            Task.FromResult(ProviderOutcome<VideoValidationResult>.Success(result));
    }
}
