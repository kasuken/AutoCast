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

public sealed class ReviewScriptJobTests
{
    private const string OnTargetHook = "A rainbow is not really an object in the sky";

    [Fact]
    public async Task RunAsync_WhenReviewPasses_MarksScriptReady()
    {
        var (channelRepository, workflowRepository, production, _) = CreateFixture(OnTargetHook, wordsPerSection: 1490);
        var provider = new FakeLlmProvider();
        var job = CreateJob(channelRepository, workflowRepository, provider);

        var outcome = await job.RunAsync(DispatchMessage(production), CancellationToken.None);

        Assert.True(outcome.IsSuccess);
        var script = production.Scripts.Single();
        Assert.Equal(ScriptStatus.Ready, script.Status);
        var review = Assert.Single(script.Reviews);
        Assert.Equal(ReviewDisposition.Pass, review.Disposition);
    }

    [Fact]
    public async Task RunAsync_WhenReviewIsCritical_FailsStepButPersistsReview()
    {
        var (channelRepository, workflowRepository, production, _) = CreateFixture(OnTargetHook, wordsPerSection: 1490);
        var provider = new StubReviewLlmProvider(ReviewFindingSeverity.Critical);
        var job = CreateJob(channelRepository, workflowRepository, provider);

        var outcome = await job.RunAsync(DispatchMessage(production), CancellationToken.None);

        Assert.False(outcome.IsSuccess);
        var script = production.Scripts.Single();
        Assert.Equal(ScriptStatus.Draft, script.Status);
        var review = Assert.Single(script.Reviews);
        Assert.Equal(ReviewDisposition.Reject, review.Disposition);
    }

    [Fact]
    public async Task RunAsync_WhenNarrationIsTooShort_AddsHighSeverityDurationFindingAndFails()
    {
        var (channelRepository, workflowRepository, production, _) = CreateFixture(OnTargetHook, wordsPerSection: 1);
        var provider = new FakeLlmProvider();
        var job = CreateJob(channelRepository, workflowRepository, provider);

        var outcome = await job.RunAsync(DispatchMessage(production), CancellationToken.None);

        Assert.False(outcome.IsSuccess);
        var review = production.Scripts.Single().Reviews.Single();
        Assert.Equal(ReviewDisposition.NeedsRevision, review.Disposition);
        Assert.Contains(review.FindingEntries, finding => finding.Description.Contains("too short"));
    }

    [Fact]
    public async Task RunAsync_WhenNarrationIsTooLong_AddsHighSeverityDurationFindingAndFails()
    {
        var (channelRepository, workflowRepository, production, _) = CreateFixture(OnTargetHook, wordsPerSection: 2000);
        var provider = new FakeLlmProvider();
        var job = CreateJob(channelRepository, workflowRepository, provider);

        var outcome = await job.RunAsync(DispatchMessage(production), CancellationToken.None);

        Assert.False(outcome.IsSuccess);
        var review = production.Scripts.Single().Reviews.Single();
        Assert.Equal(ReviewDisposition.NeedsRevision, review.Disposition);
        Assert.Contains(review.FindingEntries, finding => finding.Description.Contains("too long"));
    }

    [Fact]
    public async Task RunAsync_WhenHookRepeatsAPriorChannelScript_FlagsRepetitionAndFails()
    {
        var (channelRepository, workflowRepository, production, channel) = CreateFixture(OnTargetHook, wordsPerSection: 1490);

        // Seed a prior, unrelated production on the same channel whose script uses the identical hook.
        var priorIdea = channel.AddIdea(
            "Prior topic", "Prior angle", "Prior rationale", "General audience", 600,
            ContentIdeaProvenance.Manual("editor"), DomainTestData.At(30));
        var priorProduction = channel.AcceptIdeaAndCreateProduction(priorIdea.Id, DomainTestData.At(31));
        priorProduction.AddScript(
            OnTargetHook, "Prior intro",
            [new ScriptSectionDraft(1, "Section", "Some narration text here today.", "Visuals")],
            "Prior conclusion", "Prior CTA", DomainTestData.At(32));

        var provider = new FakeLlmProvider();
        var job = CreateJob(channelRepository, workflowRepository, provider);

        var outcome = await job.RunAsync(DispatchMessage(production), CancellationToken.None);

        Assert.False(outcome.IsSuccess);
        var review = production.Scripts.Single().Reviews.Single();
        Assert.Equal(ReviewDisposition.NeedsRevision, review.Disposition);
        Assert.Contains(review.FindingEntries, finding => finding.Description.Contains("Repetition risk"));
    }

    [Fact]
    public async Task RunAsync_WhenScriptAlreadyReady_IsIdempotentAndDoesNotAddAnotherReview()
    {
        var (channelRepository, workflowRepository, production, _) = CreateFixture(OnTargetHook, wordsPerSection: 1490);
        var provider = new FakeLlmProvider();
        var job = CreateJob(channelRepository, workflowRepository, provider);
        await job.RunAsync(DispatchMessage(production), CancellationToken.None);
        Assert.Equal(ScriptStatus.Ready, production.Scripts.Single().Status);

        var outcome = await job.RunAsync(DispatchMessage(production), CancellationToken.None);

        Assert.True(outcome.IsSuccess);
        Assert.Single(production.Scripts.Single().Reviews);
    }

    [Fact]
    public async Task RunAsync_WhenProviderFails_ReturnsFailurePassthroughWithoutPersistingAReview()
    {
        var (channelRepository, workflowRepository, production, _) = CreateFixture(OnTargetHook, wordsPerSection: 1490);
        var provider = new FakeLlmProvider();
        provider.ReviewBehavior.Mode = FakeProviderBehaviorMode.Fail;
        provider.ReviewBehavior.FailureCategory = ProviderFailureCategory.Transient;
        var job = CreateJob(channelRepository, workflowRepository, provider);

        var outcome = await job.RunAsync(DispatchMessage(production), CancellationToken.None);

        Assert.False(outcome.IsSuccess);
        Assert.Equal(ProviderFailureCategory.Transient, outcome.Failure!.Category);
        Assert.Empty(production.Scripts.Single().Reviews);
    }

    [Fact]
    public async Task RunAsync_WhenScriptGateRequiresApproval_PausesTheStepInsteadOfCompletingIt()
    {
        var (channelRepository, workflowRepository, production, _) = CreateFixture(OnTargetHook, wordsPerSection: 1490);
        var provider = new FakeLlmProvider();
        var approvalGateEvaluator = new FakeApprovalGateEvaluator().RequireApprovalFor(ApprovalGate.Script);
        var job = CreateJob(channelRepository, workflowRepository, provider, approvalGateEvaluator);

        var outcome = await job.RunAsync(DispatchMessage(production), CancellationToken.None);

        Assert.True(outcome.IsSuccess);
        Assert.True(outcome.Value!.PausedForApproval);
        var script = production.Scripts.Single();
        Assert.Equal(ScriptStatus.Ready, script.Status);
        Assert.Equal(ProductionState.WaitingForApproval, production.State);
        var approval = Assert.Single(production.Approvals);
        Assert.Equal(ApprovalGate.Script, approval.Gate);
        Assert.Equal(script.VersionNumber, approval.ArtifactVersion);
        Assert.Equal(ApprovalDecision.Pending, approval.Decision);
        var step = production.WorkflowExecutions.Single().Steps
            .Where(candidate => candidate.Key == ContentWorkflowStepKeys.ReviewScript)
            .OrderByDescending(candidate => candidate.AttemptNumber)
            .First();
        Assert.Equal(WorkflowStepStatus.WaitingForApproval, step.Status);
    }

    private static (InMemoryChannelRepository ChannelRepository, InMemoryWorkflowExecutionRepository WorkflowRepository, Production Production, Channel Channel)
        CreateFixture(string hook, int wordsPerSection)
    {
        var channel = DomainTestData.CreateChannel();
        var idea = channel.AddIdea(
            "Rainbows", "Explain refraction", "A familiar optical effect", "General audience", 600,
            ContentIdeaProvenance.Manual("editor"), DomainTestData.At(1));
        var production = channel.AcceptIdeaAndCreateProduction(idea.Id, DomainTestData.At(2));

        var research = production.AddResearchDocument("Summary", DomainTestData.At(3));
        var source = production.AddResearchSource(
            research.Id, "https://example.test/a", "Title", "Publisher", null, null,
            ["A fact."], [], [], DomainTestData.At(3));
        production.AddResearchClaim(research.Id, "A claim.", [source.Id], DomainTestData.At(3));
        production.AddResearchCounterargument(research.Id, "A counterargument.", DomainTestData.At(3));
        production.MarkResearchReady(research.Id, DomainTestData.At(3));

        var narration = string.Join(' ', Enumerable.Repeat("word", wordsPerSection));
        production.AddScript(
            hook,
            "Intro text.",
            [new ScriptSectionDraft(1, "Section", narration, "Visuals")],
            "Conclusion text.",
            "Call to action.",
            DomainTestData.At(4));

        production.StartWorkflow(DomainTestData.At(5));
        production.StartWorkflowStep(
            production.WorkflowExecutions.Single().Id, ContentWorkflowStepKeys.ReviewScript, DomainTestData.At(6), null);

        var channelRepository = new InMemoryChannelRepository();
        channelRepository.Seed(channel);
        var workflowRepository = new InMemoryWorkflowExecutionRepository(production);
        return (channelRepository, workflowRepository, production, channel);
    }

    private static WorkflowStepDispatchMessage DispatchMessage(Production production)
    {
        var execution = production.WorkflowExecutions.Single();
        var step = execution.Steps
            .Where(candidate => candidate.Key == ContentWorkflowStepKeys.ReviewScript)
            .OrderByDescending(candidate => candidate.AttemptNumber)
            .First();
        return WorkflowStepDispatchMessage.Create(
            production.Id, execution.Id, step.Id, step.Key, step.AttemptNumber, null, DomainTestData.At(7));
    }

    private static ReviewScriptJob CreateJob(
        InMemoryChannelRepository channelRepository,
        InMemoryWorkflowExecutionRepository workflowRepository,
        ILLMProvider provider,
        IApprovalGateEvaluator? approvalGateEvaluator = null) =>
        new(
            workflowRepository,
            channelRepository,
            provider,
            approvalGateEvaluator ?? new FakeApprovalGateEvaluator(),
            new ContentQualityOptions(),
            new FakeTimeProvider(DomainTestData.At(20)),
            NullLogger<ReviewScriptJob>.Instance);

    private sealed class StubReviewLlmProvider(ReviewFindingSeverity severity) : ILLMProvider
    {
        public Task<ProviderOutcome<TopicArtifact>> GenerateTopicAsync(
            TopicGenerationRequest request, ProviderCallOptions options, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<ProviderOutcome<ScriptArtifact>> GenerateScriptAsync(
            ScriptGenerationRequest request, ProviderCallOptions options, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<ProviderOutcome<ScriptReviewArtifact>> ReviewScriptAsync(
            ScriptReviewRequest request, ProviderCallOptions options, CancellationToken cancellationToken)
        {
            var findings = new[]
            {
                new ReviewFindingArtifact
                {
                    ScriptSectionId = null,
                    Severity = severity,
                    Disposition = ReviewFindingDisposition.Open,
                    Description = "Stubbed finding.",
                    RecommendedCorrection = "Fix it."
                }
            };
            var disposition = severity switch
            {
                ReviewFindingSeverity.Critical => ReviewDisposition.Reject,
                ReviewFindingSeverity.High => ReviewDisposition.NeedsRevision,
                _ => ReviewDisposition.Pass
            };
            var artifact = ScriptReviewArtifact.Create(
                request.Script.VersionNumber, disposition, "Stub", DateTimeOffset.UtcNow, findings, request.ReviewNumber);
            return Task.FromResult(ProviderOutcome<ScriptReviewArtifact>.Success(artifact));
        }

        public Task<ProviderOutcome<PublicationMetadataArtifact>> GenerateMetadataAsync(
            MetadataGenerationRequest request, ProviderCallOptions options, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }
}
