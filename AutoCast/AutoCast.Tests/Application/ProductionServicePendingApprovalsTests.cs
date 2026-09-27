using AutoCast.Application.Workflow;
using AutoCast.Domain.Channels;
using AutoCast.Domain.Enums;
using AutoCast.Domain.Productions;
using AutoCast.Tests.Domain;
using AutoCast.Tests.Support.Fakes;
using AutoCast.Web.Models;
using AutoCast.Web.Services;
using Microsoft.Extensions.Logging.Abstractions;

namespace AutoCast.Tests.Application;

/// <summary>
/// Unit tests (no database) for <see cref="ProductionService.GetPendingApprovalsAsync"/>
/// (TASK-APPROVAL-04): the real, authorized pending-approval queue backing the Approval Queue
/// page - scoped to the actor's own channel, and carrying gate-relevant review context.
/// </summary>
public sealed class ProductionServicePendingApprovalsTests
{
    private const string OwnerUserId = "owner-1";
    private const string OtherOwnerUserId = "owner-2";

    [Fact]
    public async Task GetPendingApprovalsAsync_WhenActorOwnsNoChannel_ReturnsEmpty()
    {
        var channelRepository = new InMemoryChannelRepository();
        var workflowRepository = new InMemoryWorkflowExecutionRepository(CreateBareProduction());
        var service = CreateService(workflowRepository, channelRepository);

        var result = await service.GetPendingApprovalsAsync("nobody", CancellationToken.None);

        Assert.Empty(result);
    }

    [Fact]
    public async Task GetPendingApprovalsAsync_ForScriptGate_IncludesArtifactVersionHookAndReviewFindings()
    {
        var (channelRepository, workflowRepository, script) = CreateScriptGateFixture();
        var service = CreateService(workflowRepository, channelRepository);

        var result = await service.GetPendingApprovalsAsync(OwnerUserId, CancellationToken.None);

        var pending = Assert.Single(result);
        Assert.Equal("Script", pending.Gate);
        Assert.Equal(script.VersionNumber, pending.ArtifactVersion);
        Assert.Equal(script.Hook, pending.ScriptHookPreview);
        Assert.Contains("Script", pending.WhyApprovalIsNeeded, StringComparison.OrdinalIgnoreCase);
        var finding = Assert.Single(pending.ContextFindings);
        Assert.Equal("Medium", finding.Severity);
        Assert.Equal("Unsupported claim.", finding.Description);
    }

    [Fact]
    public async Task GetPendingApprovalsAsync_ForAnotherUsersChannel_NeverReturnsTheFirstUsersApproval()
    {
        // Cross-user denial (TASK-APPROVAL-04): the queue reads only the caller's own channel, so
        // another user's channel - even an empty one - must never see a different user's pending
        // approval.
        var (channelRepository, workflowRepository, _) = CreateScriptGateFixture();
        channelRepository.Seed(DomainTestData.CreateChannel(OtherOwnerUserId));
        var service = CreateService(workflowRepository, channelRepository);

        var result = await service.GetPendingApprovalsAsync(OtherOwnerUserId, CancellationToken.None);

        Assert.Empty(result);
    }

    private static (InMemoryChannelRepository ChannelRepository, InMemoryWorkflowExecutionRepository WorkflowRepository, Script Script)
        CreateScriptGateFixture()
    {
        var channel = DomainTestData.CreateChannel(OwnerUserId);
        var idea = channel.AddIdea(
            "Rainbows", "Explain refraction", "A familiar optical effect", "General audience", 600,
            ContentIdeaProvenance.Manual("editor"), DomainTestData.At(1));
        var production = channel.AcceptIdeaAndCreateProduction(idea.Id, DomainTestData.At(2));

        var script = production.AddScript(
            "A rainbow is not an object.", "Intro.",
            [new ScriptSectionDraft(1, "Section", "Narration.", "Visual.")],
            "Conclusion.", "Subscribe.", DomainTestData.At(3));
        var section = script.Sections.Single();
        production.RecordScriptReview(
            script.Id,
            ReviewDisposition.Pass,
            "AzureOpenAI (automated review)",
            [new ReviewFindingDraft(
                section.Id, ReviewFindingSeverity.Medium, ReviewFindingDisposition.Open,
                "Unsupported claim.", "Cite a research source.")],
            DomainTestData.At(4));
        production.MarkScriptReady(script.Id, DomainTestData.At(5));

        var execution = production.StartWorkflow(DomainTestData.At(6));
        var step = production.StartWorkflowStep(execution.Id, "review-script", DomainTestData.At(7), null);
        var approval = production.RequestApproval(ApprovalGate.Script, script.VersionNumber, OwnerUserId, DomainTestData.At(8));
        production.WaitWorkflowStepForApproval(execution.Id, step.Id, approval.Id, DomainTestData.At(9));

        var channelRepository = new InMemoryChannelRepository();
        channelRepository.Seed(channel);
        var workflowRepository = new InMemoryWorkflowExecutionRepository(production);
        return (channelRepository, workflowRepository, script);
    }

    private static Production CreateBareProduction()
    {
        var channel = DomainTestData.CreateChannel(OwnerUserId);
        var idea = channel.AddIdea(
            "Rainbows", "Explain refraction", "A familiar optical effect", "General audience", 600,
            ContentIdeaProvenance.Manual("editor"), DomainTestData.At(1));
        return channel.AcceptIdeaAndCreateProduction(idea.Id, DomainTestData.At(2));
    }

    private static ProductionService CreateService(
        InMemoryWorkflowExecutionRepository workflowRepository, InMemoryChannelRepository channelRepository)
    {
        var approvalGateService = new ApprovalGateService(
            workflowRepository, channelRepository, new FakeWorkflowStepDispatcher(), TimeProvider.System,
            NullLogger<ApprovalGateService>.Instance);
        var retryCommand = new WorkflowStepRetryCommand(
            workflowRepository, channelRepository, new FakeWorkflowStepDispatcher(), TimeProvider.System,
            NullLogger<WorkflowStepRetryCommand>.Instance);
        return new ProductionService(workflowRepository, retryCommand, approvalGateService, channelRepository);
    }
}
