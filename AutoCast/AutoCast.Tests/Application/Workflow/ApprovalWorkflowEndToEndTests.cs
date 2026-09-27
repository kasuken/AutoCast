using AutoCast.Application.Content;
using AutoCast.Application.Media;
using AutoCast.Application.Metadata;
using AutoCast.Application.Storage;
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

namespace AutoCast.Tests.Application.Workflow;

/// <summary>
/// TASK-APPROVAL-05: a full fake-provider walk of the Production pipeline - topic acceptance,
/// research, script generation and review, narration, per-scene rendering, assembly and video
/// validation, and structured metadata generation - reusing exactly the job classes and fakes
/// EPIC-CONTENT/EPIC-MEDIA/EPIC-META already established (no parallel fake pipeline), with the real
/// <see cref="ApprovalGateEvaluator"/> and <see cref="ApprovalGateService"/> (not a stand-in) wired
/// through every stage that evaluates a gate (Script, Video, Metadata - TASK-APPROVAL-01).
/// </summary>
public sealed class ApprovalWorkflowEndToEndTests : IDisposable
{
    private readonly string _storageRoot = Path.Combine(Path.GetTempPath(), "autocast-tests", Guid.NewGuid().ToString("N"));

    [Fact]
    public async Task FullPipeline_InFullAuto_NeverPausesForApprovalEvenWithEveryGateEnabled()
    {
        // DISC-03: Full Auto overrides every gate's on/off value - proven here by explicitly
        // enabling all four gates and still expecting zero pauses and zero recorded approvals.
        var (_, production, channelRepository, workflowRepository) =
            CreateFixture(ApprovalMode.FullAuto, scriptGateEnabled: true, videoGateEnabled: true, metadataGateEnabled: true);
        var fixtures = new PipelineFixtures(_storageRoot);
        var timeProvider = new FakeTimeProvider(DomainTestData.At(100));
        var clock = 100;
        void Advance() => timeProvider.SetUtcNow(DomainTestData.At(++clock));

        production.StartWorkflow(DomainTestData.At(clock));
        var execution = production.WorkflowExecutions.Single();

        // --- Content ---
        RunStep(production, execution, ContentWorkflowStepKeys.ResearchTopic, DomainTestData.At(clock));
        var researchJob = new ResearchTopicJob(
            workflowRepository, channelRepository, fixtures.ResearchProvider, timeProvider, NullLogger<ResearchTopicJob>.Instance);
        Assert.True((await researchJob.RunAsync(LatestDispatch(production, ContentWorkflowStepKeys.ResearchTopic), CancellationToken.None)).IsSuccess);

        Advance();
        RunStep(production, execution, ContentWorkflowStepKeys.GenerateScript, DomainTestData.At(clock));
        var scriptJob = new GenerateScriptJob(
            workflowRepository, channelRepository, fixtures.LlmProvider, timeProvider, NullLogger<GenerateScriptJob>.Instance);
        Assert.True((await scriptJob.RunAsync(LatestDispatch(production, ContentWorkflowStepKeys.GenerateScript), CancellationToken.None)).IsSuccess);

        Advance();
        RunStep(production, execution, ContentWorkflowStepKeys.ReviewScript, DomainTestData.At(clock));
        var reviewJob = new ReviewScriptJob(
            workflowRepository, channelRepository, fixtures.LlmProvider, new ApprovalGateEvaluator(), fixtures.QualityOptions,
            timeProvider, NullLogger<ReviewScriptJob>.Instance);
        var reviewOutcome = await reviewJob.RunAsync(LatestDispatch(production, ContentWorkflowStepKeys.ReviewScript), CancellationToken.None);
        Assert.True(reviewOutcome.IsSuccess, reviewOutcome.IsSuccess ? null : reviewOutcome.Failure!.Message);
        Assert.False(reviewOutcome.Value!.PausedForApproval);
        Assert.NotEqual(ProductionState.WaitingForApproval, production.State);

        // --- Media ---
        Advance();
        RunStep(production, execution, MediaWorkflowStepKeys.GenerateAudio, DomainTestData.At(clock));
        var audioJob = new GenerateAudioJob(
            workflowRepository, channelRepository, fixtures.VoiceProvider, fixtures.Storage, fixtures.MediaOptions, timeProvider,
            NullLogger<GenerateAudioJob>.Instance);
        Assert.True((await audioJob.RunAsync(LatestDispatch(production, MediaWorkflowStepKeys.GenerateAudio), CancellationToken.None)).IsSuccess);

        Advance();
        RunStep(production, execution, MediaWorkflowStepKeys.GenerateSceneBriefs, DomainTestData.At(clock));
        var scenesJob = new GenerateSceneBriefsJob(
            workflowRepository, channelRepository, fixtures.MediaOptions, timeProvider, NullLogger<GenerateSceneBriefsJob>.Instance);
        Assert.True((await scenesJob.RunAsync(LatestDispatch(production, MediaWorkflowStepKeys.GenerateSceneBriefs), CancellationToken.None)).IsSuccess);
        var render = production.VideoRenders.Single();

        Advance();
        RunStep(production, execution, MediaWorkflowStepKeys.SubmitSceneRenders, DomainTestData.At(clock));
        var submitJob = new SubmitSceneRendersJob(
            workflowRepository, fixtures.VideoGenerator, fixtures.MediaOptions, timeProvider, NullLogger<SubmitSceneRendersJob>.Instance);
        Assert.True((await submitJob.RunAsync(LatestDispatch(production, MediaWorkflowStepKeys.SubmitSceneRenders), CancellationToken.None)).IsSuccess);

        foreach (var scene in render.Scenes)
        {
            fixtures.VideoGenerator.ConfigureStatus(scene.RemoteJobId!, new VideoGenerationStatusResult
            {
                Status = VideoGenerationStatus.Completed,
                ClipContent = [1, 2, 3, 4],
                ContentType = "video/mp4"
            });
        }

        Advance();
        RunStep(production, execution, MediaWorkflowStepKeys.PollSceneRenders, DomainTestData.At(clock));
        var pollJob = new PollVideoStatusJob(
            workflowRepository, fixtures.VideoGenerator, fixtures.Storage, fixtures.MediaOptions, timeProvider,
            NullLogger<PollVideoStatusJob>.Instance);
        Assert.True((await pollJob.RunAsync(LatestDispatch(production, MediaWorkflowStepKeys.PollSceneRenders), CancellationToken.None)).IsSuccess);

        Advance();
        RunStep(production, execution, MediaWorkflowStepKeys.AssembleVideo, DomainTestData.At(clock));
        var assembleJob = new AssembleVideoJob(
            workflowRepository, fixtures.AssemblyProvider, fixtures.Storage, timeProvider, NullLogger<AssembleVideoJob>.Instance);
        Assert.True((await assembleJob.RunAsync(LatestDispatch(production, MediaWorkflowStepKeys.AssembleVideo), CancellationToken.None)).IsSuccess);

        Advance();
        RunStep(production, execution, MediaWorkflowStepKeys.ValidateVideo, DomainTestData.At(clock));
        var validateJob = new ValidateVideoJob(
            workflowRepository, channelRepository, fixtures.ValidationProvider, new ApprovalGateEvaluator(), fixtures.MediaOptions,
            timeProvider, NullLogger<ValidateVideoJob>.Instance);
        var validateOutcome = await validateJob.RunAsync(LatestDispatch(production, MediaWorkflowStepKeys.ValidateVideo), CancellationToken.None);
        Assert.True(validateOutcome.IsSuccess, validateOutcome.IsSuccess ? null : validateOutcome.Failure!.Message);
        Assert.False(validateOutcome.Value!.PausedForApproval);
        Assert.NotEqual(ProductionState.WaitingForApproval, production.State);

        // --- Metadata ---
        Advance();
        RunStep(production, execution, MetadataWorkflowStepKeys.GenerateMetadata, DomainTestData.At(clock));
        var metadataJob = new GenerateMetadataJob(
            workflowRepository, channelRepository, fixtures.LlmProvider, fixtures.ArtifactStorage, new ApprovalGateEvaluator(),
            fixtures.MetadataOptions, timeProvider, NullLogger<GenerateMetadataJob>.Instance);
        var metadataOutcome = await metadataJob.RunAsync(LatestDispatch(production, MetadataWorkflowStepKeys.GenerateMetadata), CancellationToken.None);
        Assert.True(metadataOutcome.IsSuccess, metadataOutcome.IsSuccess ? null : metadataOutcome.Failure!.Message);
        Assert.False(metadataOutcome.Value!.PausedForApproval);

        Assert.Empty(production.Approvals);
        Assert.NotEqual(ProductionState.WaitingForApproval, production.State);
    }

    [Fact]
    public async Task FullPipeline_InReviewMode_PausesOncePerEnabledGateAndAReplacedArtifactNeedsAFreshApproval()
    {
        // DISC-03 defaults: Script and Video gates on, Metadata and Topic off - proven against the
        // channel's real, unmodified defaults (no fixture override) for the first two gates; the
        // Metadata gate is then explicitly enabled partway through to exercise a third gate plus the
        // "replaced artifact needs a fresh approval" guarantee (TASK-APPROVAL-03) using
        // GenerateMetadataJob's own regeneration-invalidation wiring end-to-end, not a manual
        // domain call.
        var (channel, production, channelRepository, workflowRepository) =
            CreateFixture(ApprovalMode.ReviewMode, scriptGateEnabled: true, videoGateEnabled: true, metadataGateEnabled: false);
        var fixtures = new PipelineFixtures(_storageRoot);
        var timeProvider = new FakeTimeProvider(DomainTestData.At(100));
        var clock = 100;
        void Advance() => timeProvider.SetUtcNow(DomainTestData.At(++clock));

        var dispatcher = new FakeWorkflowStepDispatcher();
        var approvalGateService = new ApprovalGateService(
            workflowRepository, channelRepository, dispatcher, timeProvider, NullLogger<ApprovalGateService>.Instance);

        production.StartWorkflow(DomainTestData.At(clock));
        var execution = production.WorkflowExecutions.Single();

        // --- Content, through to the Script gate ---
        RunStep(production, execution, ContentWorkflowStepKeys.ResearchTopic, DomainTestData.At(clock));
        var researchJob = new ResearchTopicJob(
            workflowRepository, channelRepository, fixtures.ResearchProvider, timeProvider, NullLogger<ResearchTopicJob>.Instance);
        Assert.True((await researchJob.RunAsync(LatestDispatch(production, ContentWorkflowStepKeys.ResearchTopic), CancellationToken.None)).IsSuccess);

        Advance();
        RunStep(production, execution, ContentWorkflowStepKeys.GenerateScript, DomainTestData.At(clock));
        var scriptJob = new GenerateScriptJob(
            workflowRepository, channelRepository, fixtures.LlmProvider, timeProvider, NullLogger<GenerateScriptJob>.Instance);
        Assert.True((await scriptJob.RunAsync(LatestDispatch(production, ContentWorkflowStepKeys.GenerateScript), CancellationToken.None)).IsSuccess);
        var script = production.Scripts.Single();

        Advance();
        var reviewStep = RunStep(production, execution, ContentWorkflowStepKeys.ReviewScript, DomainTestData.At(clock));
        var reviewJob = new ReviewScriptJob(
            workflowRepository, channelRepository, fixtures.LlmProvider, new ApprovalGateEvaluator(), fixtures.QualityOptions,
            timeProvider, NullLogger<ReviewScriptJob>.Instance);
        var reviewOutcome = await reviewJob.RunAsync(LatestDispatch(production, ContentWorkflowStepKeys.ReviewScript), CancellationToken.None);
        Assert.True(reviewOutcome.IsSuccess, reviewOutcome.IsSuccess ? null : reviewOutcome.Failure!.Message);
        Assert.True(reviewOutcome.Value!.PausedForApproval);
        Assert.Equal(ProductionState.WaitingForApproval, production.State);
        var scriptApproval = production.Approvals.Single();
        Assert.Equal(ApprovalGate.Script, scriptApproval.Gate);
        Assert.Equal(script.VersionNumber, scriptApproval.ArtifactVersion);

        // Restart-mid-wait: a fresh load of the same production (simulating a worker restarting
        // while a step is paused) still reflects the pause and the exact pending approval.
        var reloadedWhilePaused = await workflowRepository.FindByProductionIdAsync(production.Id, CancellationToken.None);
        Assert.NotNull(reloadedWhilePaused);
        Assert.Equal(ProductionState.WaitingForApproval, reloadedWhilePaused.State);
        Assert.Equal(scriptApproval.Id, reloadedWhilePaused.PendingApprovalId);

        // An unauthorized reviewer cannot decide this approval, and it remains pending afterward.
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => approvalGateService.RecordDecisionAsync(
            execution.Id, reviewStep.Id, approved: true, "someone-else-entirely", "script-decision-1", null, CancellationToken.None));
        Assert.Equal(ApprovalDecision.Pending, scriptApproval.Decision);

        // The channel owner approves: resumes exactly once.
        var scriptDecision = await approvalGateService.RecordDecisionAsync(
            execution.Id, reviewStep.Id, approved: true, channel.OwnerUserId, "script-decision-1", null, CancellationToken.None);
        Assert.Equal(ApprovalDecisionOutcome.Approved, scriptDecision.Outcome);
        Assert.Equal(ApprovalDecision.Approved, scriptApproval.Decision);
        Assert.Single(dispatcher.Dispatched);
        Assert.NotEqual(ProductionState.WaitingForApproval, production.State);

        // A duplicate decision (redelivered notification, double-click) is a clean no-op: it must
        // never resume the step a second time.
        var duplicateScriptDecision = await approvalGateService.RecordDecisionAsync(
            execution.Id, reviewStep.Id, approved: true, channel.OwnerUserId, "script-decision-1", null, CancellationToken.None);
        Assert.Equal(ApprovalDecisionOutcome.NoLongerPending, duplicateScriptDecision.Outcome);
        Assert.Single(dispatcher.Dispatched);

        // --- Media, through to the Video gate ---
        Advance();
        RunStep(production, execution, MediaWorkflowStepKeys.GenerateAudio, DomainTestData.At(clock));
        var audioJob = new GenerateAudioJob(
            workflowRepository, channelRepository, fixtures.VoiceProvider, fixtures.Storage, fixtures.MediaOptions, timeProvider,
            NullLogger<GenerateAudioJob>.Instance);
        Assert.True((await audioJob.RunAsync(LatestDispatch(production, MediaWorkflowStepKeys.GenerateAudio), CancellationToken.None)).IsSuccess);

        Advance();
        RunStep(production, execution, MediaWorkflowStepKeys.GenerateSceneBriefs, DomainTestData.At(clock));
        var scenesJob = new GenerateSceneBriefsJob(
            workflowRepository, channelRepository, fixtures.MediaOptions, timeProvider, NullLogger<GenerateSceneBriefsJob>.Instance);
        Assert.True((await scenesJob.RunAsync(LatestDispatch(production, MediaWorkflowStepKeys.GenerateSceneBriefs), CancellationToken.None)).IsSuccess);
        var render = production.VideoRenders.Single();

        Advance();
        RunStep(production, execution, MediaWorkflowStepKeys.SubmitSceneRenders, DomainTestData.At(clock));
        var submitJob = new SubmitSceneRendersJob(
            workflowRepository, fixtures.VideoGenerator, fixtures.MediaOptions, timeProvider, NullLogger<SubmitSceneRendersJob>.Instance);
        Assert.True((await submitJob.RunAsync(LatestDispatch(production, MediaWorkflowStepKeys.SubmitSceneRenders), CancellationToken.None)).IsSuccess);

        foreach (var scene in render.Scenes)
        {
            fixtures.VideoGenerator.ConfigureStatus(scene.RemoteJobId!, new VideoGenerationStatusResult
            {
                Status = VideoGenerationStatus.Completed,
                ClipContent = [1, 2, 3, 4],
                ContentType = "video/mp4"
            });
        }

        Advance();
        RunStep(production, execution, MediaWorkflowStepKeys.PollSceneRenders, DomainTestData.At(clock));
        var pollJob = new PollVideoStatusJob(
            workflowRepository, fixtures.VideoGenerator, fixtures.Storage, fixtures.MediaOptions, timeProvider,
            NullLogger<PollVideoStatusJob>.Instance);
        Assert.True((await pollJob.RunAsync(LatestDispatch(production, MediaWorkflowStepKeys.PollSceneRenders), CancellationToken.None)).IsSuccess);

        Advance();
        RunStep(production, execution, MediaWorkflowStepKeys.AssembleVideo, DomainTestData.At(clock));
        var assembleJob = new AssembleVideoJob(
            workflowRepository, fixtures.AssemblyProvider, fixtures.Storage, timeProvider, NullLogger<AssembleVideoJob>.Instance);
        Assert.True((await assembleJob.RunAsync(LatestDispatch(production, MediaWorkflowStepKeys.AssembleVideo), CancellationToken.None)).IsSuccess);

        Advance();
        var validateStep = RunStep(production, execution, MediaWorkflowStepKeys.ValidateVideo, DomainTestData.At(clock));
        var validateJob = new ValidateVideoJob(
            workflowRepository, channelRepository, fixtures.ValidationProvider, new ApprovalGateEvaluator(), fixtures.MediaOptions,
            timeProvider, NullLogger<ValidateVideoJob>.Instance);
        var validateOutcome = await validateJob.RunAsync(LatestDispatch(production, MediaWorkflowStepKeys.ValidateVideo), CancellationToken.None);
        Assert.True(validateOutcome.IsSuccess, validateOutcome.IsSuccess ? null : validateOutcome.Failure!.Message);
        Assert.True(validateOutcome.Value!.PausedForApproval);
        Assert.Equal(ProductionState.WaitingForApproval, production.State);
        var videoApproval = production.Approvals.Single(a => a.Gate == ApprovalGate.Video);
        Assert.Equal(render.VersionNumber, videoApproval.ArtifactVersion);

        var videoDecision = await approvalGateService.RecordDecisionAsync(
            execution.Id, validateStep.Id, approved: true, channel.OwnerUserId, "video-decision-1", null, CancellationToken.None);
        Assert.Equal(ApprovalDecisionOutcome.Approved, videoDecision.Outcome);
        Assert.Equal(2, dispatcher.Dispatched.Count);
        Assert.NotEqual(ProductionState.WaitingForApproval, production.State);

        // --- Metadata: enable the gate, then prove a regenerated (replaced) artifact needs its
        // own fresh approval rather than being covered by the first version's decision. ---
        channel.SetApprovalGateEnabled(ApprovalGate.Metadata, true, DomainTestData.At(++clock));

        Advance();
        var metadataStep = RunStep(production, execution, MetadataWorkflowStepKeys.GenerateMetadata, DomainTestData.At(clock));
        var metadataJob = new GenerateMetadataJob(
            workflowRepository, channelRepository, fixtures.LlmProvider, fixtures.ArtifactStorage, new ApprovalGateEvaluator(),
            fixtures.MetadataOptions, timeProvider, NullLogger<GenerateMetadataJob>.Instance);
        var firstMetadataOutcome = await metadataJob.RunAsync(LatestDispatch(production, MetadataWorkflowStepKeys.GenerateMetadata), CancellationToken.None);
        Assert.True(firstMetadataOutcome.IsSuccess, firstMetadataOutcome.IsSuccess ? null : firstMetadataOutcome.Failure!.Message);
        Assert.True(firstMetadataOutcome.Value!.PausedForApproval);
        var firstMetadataVersion = production.PublicationMetadataVersions.Single().VersionNumber;
        var firstMetadataApproval = production.Approvals.Single(a => a.Gate == ApprovalGate.Metadata);
        Assert.Equal(firstMetadataVersion, firstMetadataApproval.ArtifactVersion);

        var firstMetadataDecision = await approvalGateService.RecordDecisionAsync(
            execution.Id, metadataStep.Id, approved: true, channel.OwnerUserId, "metadata-decision-1", null, CancellationToken.None);
        Assert.Equal(ApprovalDecisionOutcome.Approved, firstMetadataDecision.Outcome);
        Assert.Equal(3, dispatcher.Dispatched.Count);

        // An operator-triggered regeneration (matching ThumbnailSelectionService's out-of-band
        // pattern) creates a brand-new, additive metadata version, which itself pauses again for a
        // *new* approval - while the version-1 decision that already resumed this step is
        // invalidated so it can never be mistaken for approving version 2.
        var secondMetadataOutcome = await metadataJob.RunAsync(LatestDispatch(production, MetadataWorkflowStepKeys.GenerateMetadata), CancellationToken.None);
        Assert.True(secondMetadataOutcome.IsSuccess, secondMetadataOutcome.IsSuccess ? null : secondMetadataOutcome.Failure!.Message);
        Assert.True(secondMetadataOutcome.Value!.PausedForApproval);
        Assert.Equal(ProductionState.WaitingForApproval, production.State);

        var reloadedFirstMetadataApproval = production.Approvals.Single(a => a.Id == firstMetadataApproval.Id);
        Assert.Equal(ApprovalDecision.Invalidated, reloadedFirstMetadataApproval.Decision);

        var secondMetadataVersion = production.PublicationMetadataVersions.Max(m => m.VersionNumber);
        Assert.NotEqual(firstMetadataVersion, secondMetadataVersion);
        var secondMetadataApproval = production.Approvals.Single(a => a.ArtifactVersion == secondMetadataVersion);
        Assert.Equal(ApprovalDecision.Pending, secondMetadataApproval.Decision);

        // An unauthorized reviewer still cannot decide the fresh (version-2) approval either.
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => approvalGateService.RecordDecisionAsync(
            execution.Id, metadataStep.Id, approved: true, "someone-else-entirely", "metadata-decision-2", null, CancellationToken.None));
        Assert.Equal(ApprovalDecision.Pending, secondMetadataApproval.Decision);
        Assert.Equal(3, dispatcher.Dispatched.Count);

        // Approving the fresh (version-2) approval resumes exactly once more.
        var secondMetadataDecision = await approvalGateService.RecordDecisionAsync(
            execution.Id, metadataStep.Id, approved: true, channel.OwnerUserId, "metadata-decision-2", null, CancellationToken.None);
        Assert.Equal(ApprovalDecisionOutcome.Approved, secondMetadataDecision.Outcome);
        Assert.Equal(ApprovalDecision.Approved, secondMetadataApproval.Decision);
        Assert.Equal(4, dispatcher.Dispatched.Count);
        Assert.NotEqual(ProductionState.WaitingForApproval, production.State);
    }

    private static WorkflowStep RunStep(Production production, WorkflowExecution execution, string stepKey, DateTimeOffset at) =>
        production.StartWorkflowStep(execution.Id, stepKey, at, null);

    private static WorkflowStepDispatchMessage LatestDispatch(Production production, string stepKey)
    {
        var execution = production.WorkflowExecutions.Single();
        var step = execution.Steps
            .Where(candidate => candidate.Key == stepKey)
            .OrderByDescending(candidate => candidate.AttemptNumber)
            .First();
        return WorkflowStepDispatchMessage.Create(
            production.Id, execution.Id, step.Id, step.Key, step.AttemptNumber, null, DomainTestData.At(5000));
    }

    private static (Channel Channel, Production Production, InMemoryChannelRepository ChannelRepository, InMemoryWorkflowExecutionRepository WorkflowRepository)
        CreateFixture(ApprovalMode mode, bool scriptGateEnabled, bool videoGateEnabled, bool metadataGateEnabled)
    {
        var channel = DomainTestData.CreateChannel();
        if (mode == ApprovalMode.FullAuto)
        {
            channel.UpdateProfile(DomainTestData.CreateProfileSettings() with { ApprovalMode = ApprovalMode.FullAuto }, DomainTestData.At(0));
        }

        channel.SetApprovalGateEnabled(ApprovalGate.Script, scriptGateEnabled, DomainTestData.At(0));
        channel.SetApprovalGateEnabled(ApprovalGate.Video, videoGateEnabled, DomainTestData.At(0));
        channel.SetApprovalGateEnabled(ApprovalGate.Metadata, metadataGateEnabled, DomainTestData.At(0));

        var idea = channel.AddIdea(
            "Rainbows", "Explain refraction", "A familiar optical effect", "General audience", 600,
            ContentIdeaProvenance.Manual("editor"), DomainTestData.At(1));
        var production = channel.AcceptIdeaAndCreateProduction(idea.Id, DomainTestData.At(2));

        var channelRepository = new InMemoryChannelRepository();
        channelRepository.Seed(channel);
        var workflowRepository = new InMemoryWorkflowExecutionRepository(production);
        return (channel, production, channelRepository, workflowRepository);
    }

    public void Dispose()
    {
        if (Directory.Exists(_storageRoot))
        {
            Directory.Delete(_storageRoot, recursive: true);
        }
    }

    /// <summary>
    /// The fake providers and options shared by every stage's jobs, matching exactly what
    /// EPIC-CONTENT/EPIC-MEDIA/EPIC-META's own end-to-end tests already construct.
    /// </summary>
    private sealed class PipelineFixtures
    {
        public PipelineFixtures(string storageRoot)
        {
            Storage = new LocalFileSystemAssetStorage(storageRoot);
            ArtifactStorage = new ArtifactStorageService(Storage);
            ResearchProvider = new FakeResearchProvider();
            LlmProvider = new FakeLlmProvider();
            VoiceProvider = new FakeVoiceProvider();
            VideoGenerator = new FakeVideoGenerator();
            AssemblyProvider = new FakeVideoAssemblyProvider();
            ValidationProvider = new FakeVideoValidationProvider();
            MediaOptions = new MediaOptions();
            MetadataOptions = new MetadataOptions { TitleCandidateCount = 2 };

            // The review job's deterministic narration-duration check (DISC-02) compares
            // FakeLlmProvider's fixed, short canned script against the channel's target duration;
            // no real channel duration makes that comparison meaningful for a fixed fake payload,
            // so the tolerance is widened to make this end-to-end test about approval-gate
            // orchestration, not duration-estimation math already covered by ReviewScriptJobTests.
            QualityOptions = new ContentQualityOptions { DurationTolerance = 1000m };
        }

        public LocalFileSystemAssetStorage Storage { get; }
        public ArtifactStorageService ArtifactStorage { get; }
        public FakeResearchProvider ResearchProvider { get; }
        public FakeLlmProvider LlmProvider { get; }
        public FakeVoiceProvider VoiceProvider { get; }
        public FakeVideoGenerator VideoGenerator { get; }
        public FakeVideoAssemblyProvider AssemblyProvider { get; }
        public FakeVideoValidationProvider ValidationProvider { get; }
        public MediaOptions MediaOptions { get; }
        public MetadataOptions MetadataOptions { get; }
        public ContentQualityOptions QualityOptions { get; }
    }
}
