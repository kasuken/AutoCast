using AutoCast.Application.Workflow;
using AutoCast.Domain.Channels;
using AutoCast.Domain.Enums;
using AutoCast.Domain.Productions;
using AutoCast.Tests.Domain;
using AutoCast.Tests.Support.Fakes;
using AutoCast.Web.Services;
using Microsoft.Extensions.Logging.Abstractions;

namespace AutoCast.Tests.Application;

/// <summary>
/// Unit tests (no database) for <see cref="ProductionService.DecideWorkflowApprovalAsync"/>
/// (TASK-APPROVAL-02): approve, reject, "request regeneration", a stale/duplicate decision, and an
/// unauthorized actor being indistinguishable from a step that does not exist at all.
/// </summary>
public sealed class ProductionServiceApprovalDecisionTests
{
    private const string OwnerUserId = "owner-1";
    private const string OtherUserId = "someone-else";

    [Fact]
    public async Task DecideWorkflowApprovalAsync_WhenApproved_ResumesTheStep()
    {
        var (service, production, executionId, stepId) = CreateFixture();

        var result = await service.DecideWorkflowApprovalAsync(
            executionId, stepId, approved: true, OwnerUserId, reason: null, CancellationToken.None);

        Assert.True(result.Success);
        var approval = Assert.Single(production.Approvals);
        Assert.Equal(ApprovalDecision.Approved, approval.Decision);
    }

    [Fact]
    public async Task DecideWorkflowApprovalAsync_WhenRejectedOutright_FailsTheStepWithThePlainReason()
    {
        var (service, production, executionId, stepId) = CreateFixture();

        var result = await service.DecideWorkflowApprovalAsync(
            executionId, stepId, approved: false, OwnerUserId, reason: "Does not meet brand guidelines.", CancellationToken.None);

        Assert.True(result.Success);
        var approval = Assert.Single(production.Approvals);
        Assert.Equal(ApprovalDecision.Rejected, approval.Decision);
        Assert.Equal("Does not meet brand guidelines.", approval.Reason);
        Assert.False(RegenerationRequest.IsRegenerationReason(approval.Reason));
    }

    [Fact]
    public async Task DecideWorkflowApprovalAsync_WhenRegenerationRequested_TagsTheReasonDistinctlyFromAPlainRejection()
    {
        var (service, production, executionId, stepId) = CreateFixture();

        var result = await service.DecideWorkflowApprovalAsync(
            executionId, stepId, approved: false, OwnerUserId, reason: "Pacing is off in section 2.",
            CancellationToken.None, isRegenerationRequest: true);

        Assert.True(result.Success);
        var approval = Assert.Single(production.Approvals);
        Assert.Equal(ApprovalDecision.Rejected, approval.Decision);
        Assert.True(RegenerationRequest.IsRegenerationReason(approval.Reason));
        Assert.Contains("Pacing is off in section 2.", approval.Reason);
        // The waiting step still fails terminally and non-retryably: the domain does not model
        // regeneration as a distinct resumable outcome (TASK-APPROVAL-02), only the recorded reason
        // differs from a plain rejection.
        Assert.Equal(ProductionState.Failed, production.State);
        Assert.False(production.Retryable);
    }

    [Fact]
    public async Task DecideWorkflowApprovalAsync_WhenTheSameDecisionIsRecordedTwice_TheSecondIsACleanNoOp()
    {
        var (service, _, executionId, stepId) = CreateFixture();

        var first = await service.DecideWorkflowApprovalAsync(
            executionId, stepId, approved: true, OwnerUserId, reason: null, CancellationToken.None);
        var second = await service.DecideWorkflowApprovalAsync(
            executionId, stepId, approved: true, OwnerUserId, reason: null, CancellationToken.None);

        Assert.True(first.Success);
        Assert.False(second.Success);
        Assert.NotEmpty(second.Message);
    }

    [Fact]
    public async Task DecideWorkflowApprovalAsync_ForAnUnauthorizedActor_ReturnsTheSameResultAsAStepThatDoesNotExist()
    {
        var (service, _, executionId, stepId) = CreateFixture();

        var unauthorized = await service.DecideWorkflowApprovalAsync(
            executionId, stepId, approved: true, OtherUserId, reason: null, CancellationToken.None);
        var notFound = await service.DecideWorkflowApprovalAsync(
            Guid.NewGuid(), Guid.NewGuid(), approved: true, OwnerUserId, reason: null, CancellationToken.None);

        Assert.False(unauthorized.Success);
        Assert.False(notFound.Success);
        Assert.Equal(notFound.Message, unauthorized.Message);
    }

    private static (ProductionService Service, Production Production, Guid ExecutionId, Guid StepId) CreateFixture()
    {
        var channel = DomainTestData.CreateChannel(OwnerUserId);
        var idea = channel.AddIdea(
            "Rainbows", "Explain refraction", "A familiar optical effect", "General audience", 600,
            ContentIdeaProvenance.Manual("editor"), DomainTestData.At(1));
        var production = channel.AcceptIdeaAndCreateProduction(idea.Id, DomainTestData.At(2));
        var execution = production.StartWorkflow(DomainTestData.At(3));
        var step = production.StartWorkflowStep(execution.Id, "generate-thumbnail", DomainTestData.At(4), null);

        var channelRepository = new InMemoryChannelRepository();
        channelRepository.Seed(channel);
        var workflowRepository = new InMemoryWorkflowExecutionRepository(production);

        var approvalGateService = new ApprovalGateService(
            workflowRepository, channelRepository, new FakeWorkflowStepDispatcher(), TimeProvider.System,
            NullLogger<ApprovalGateService>.Instance);
        approvalGateService.RequestApprovalAsync(
            execution.Id, step.Id, ApprovalGate.Topic, artifactVersion: 1, OwnerUserId, CancellationToken.None)
            .GetAwaiter().GetResult();

        var retryCommand = new WorkflowStepRetryCommand(
            workflowRepository, channelRepository, new FakeWorkflowStepDispatcher(), TimeProvider.System,
            NullLogger<WorkflowStepRetryCommand>.Instance);

        var service = new ProductionService(workflowRepository, retryCommand, approvalGateService, channelRepository);
        return (service, production, execution.Id, step.Id);
    }
}
