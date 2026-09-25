using AutoCast.Application.Abstractions;
using AutoCast.Application.Workflow;
using AutoCast.Domain.Channels;
using AutoCast.Domain.Enums;
using AutoCast.Domain.Productions;
using AutoCast.Infrastructure.Persistence;
using AutoCast.Tests.Domain;
using AutoCast.Tests.Support;
using AutoCast.Tests.Support.Fakes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace AutoCast.Tests.Infrastructure;

/// <summary>
/// Real-Postgres integration tests proving <see cref="ApprovalGateService"/>'s pause/resume
/// durability, duplicate-decision handling, rejection outcome, and cancellation-race behavior
/// (EPIC-WF TASK-WF-08).
/// </summary>
[Collection(PostgreSqlCollection.Name)]
public sealed class ApprovalGateServiceTests(PostgreSqlFixture fixture)
{
    [Fact]
    [Trait("Category", "Integration")]
    public async Task Requesting_approval_pauses_the_step_and_survives_a_simulated_restart()
    {
        await using var database = await fixture.CreateIsolatedDatabaseAsync();
        using var factory = new AutoCastWebApplicationFactory(database.ConnectionString);

        var (productionId, executionId, stepId, ownerUserId) = await SeedRunningStepAsync(factory);

        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var service = CreateService(scope, new FakeWorkflowStepDispatcher());
            await service.RequestApprovalAsync(
                executionId, stepId, ApprovalGate.Topic, artifactVersion: 1, ownerUserId, CancellationToken.None);
        }

        // Simulate the process restarting: a brand-new scope (and DbContext) reloads the production
        // from Postgres rather than reusing any in-memory state.
        await using var restartScope = factory.Services.CreateAsyncScope();
        var repository = restartScope.ServiceProvider.GetRequiredService<IWorkflowExecutionRepository>();
        var reloaded = await repository.FindByWorkflowExecutionIdAsync(executionId, CancellationToken.None);
        Assert.NotNull(reloaded);
        Assert.Equal(ProductionState.WaitingForApproval, reloaded.State);
        var execution = reloaded.GetWorkflow(executionId);
        Assert.Equal(WorkflowExecutionStatus.WaitingForApproval, execution.Status);
        var step = execution.Steps.Single(candidate => candidate.Id == stepId);
        Assert.Equal(WorkflowStepStatus.WaitingForApproval, step.Status);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task Approving_a_paused_step_resumes_it_and_dispatches_the_same_attempt()
    {
        await using var database = await fixture.CreateIsolatedDatabaseAsync();
        using var factory = new AutoCastWebApplicationFactory(database.ConnectionString);

        var (productionId, executionId, stepId, ownerUserId) = await SeedRunningStepAsync(factory);
        await RequestApprovalAsync(factory, executionId, stepId, ownerUserId);

        var dispatcher = new FakeWorkflowStepDispatcher();
        ApprovalDecisionResult result;
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var service = CreateService(scope, dispatcher);
            result = await service.RecordDecisionAsync(
                executionId, stepId, approved: true, ownerUserId, "decision-1", reason: null, CancellationToken.None);
        }

        Assert.Equal(ApprovalDecisionOutcome.Approved, result.Outcome);
        Assert.NotNull(result.Step);
        Assert.Equal(WorkflowStepStatus.Running, result.Step!.Status);
        var dispatched = Assert.Single(dispatcher.Dispatched);
        Assert.Equal(stepId, dispatched.WorkflowStepId);
        Assert.Equal(result.Step.AttemptNumber, dispatched.AttemptNumber);

        await using var verifyScope = factory.Services.CreateAsyncScope();
        var repository = verifyScope.ServiceProvider.GetRequiredService<IWorkflowExecutionRepository>();
        var production = await repository.FindByWorkflowExecutionIdAsync(executionId, CancellationToken.None);
        Assert.NotNull(production);
        Assert.NotEqual(ProductionState.WaitingForApproval, production.State);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task Recording_the_same_decision_twice_only_resumes_once()
    {
        await using var database = await fixture.CreateIsolatedDatabaseAsync();
        using var factory = new AutoCastWebApplicationFactory(database.ConnectionString);

        var (productionId, executionId, stepId, ownerUserId) = await SeedRunningStepAsync(factory);
        await RequestApprovalAsync(factory, executionId, stepId, ownerUserId);

        var firstDispatcher = new FakeWorkflowStepDispatcher();
        await using (var firstScope = factory.Services.CreateAsyncScope())
        {
            var service = CreateService(firstScope, firstDispatcher);
            var firstResult = await service.RecordDecisionAsync(
                executionId, stepId, approved: true, ownerUserId, "decision-1", reason: null, CancellationToken.None);
            Assert.Equal(ApprovalDecisionOutcome.Approved, firstResult.Outcome);
        }

        Assert.Single(firstDispatcher.Dispatched);

        var secondDispatcher = new FakeWorkflowStepDispatcher();
        await using (var secondScope = factory.Services.CreateAsyncScope())
        {
            var service = CreateService(secondScope, secondDispatcher);
            var secondResult = await service.RecordDecisionAsync(
                executionId, stepId, approved: true, ownerUserId, "decision-1", reason: null, CancellationToken.None);
            Assert.Equal(ApprovalDecisionOutcome.NoLongerPending, secondResult.Outcome);
            Assert.Null(secondResult.Step);
        }

        Assert.Empty(secondDispatcher.Dispatched);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task Rejecting_a_paused_step_fails_it_terminally_and_it_cannot_be_retried()
    {
        await using var database = await fixture.CreateIsolatedDatabaseAsync();
        using var factory = new AutoCastWebApplicationFactory(database.ConnectionString);

        var (productionId, executionId, stepId, ownerUserId) = await SeedRunningStepAsync(factory);
        await RequestApprovalAsync(factory, executionId, stepId, ownerUserId);

        var dispatcher = new FakeWorkflowStepDispatcher();
        ApprovalDecisionResult result;
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var service = CreateService(scope, dispatcher);
            result = await service.RecordDecisionAsync(
                executionId,
                stepId,
                approved: false,
                ownerUserId,
                "decision-reject",
                reason: "Does not meet brand guidelines.",
                CancellationToken.None);
        }

        Assert.Equal(ApprovalDecisionOutcome.Rejected, result.Outcome);
        Assert.NotNull(result.Step);
        Assert.Equal(WorkflowStepStatus.Failed, result.Step!.Status);
        Assert.False(result.Step.Retryable);
        // A rejection never re-enters the dispatch path - there is nothing to resume.
        Assert.Empty(dispatcher.Dispatched);

        await using var verifyScope = factory.Services.CreateAsyncScope();
        var repository = verifyScope.ServiceProvider.GetRequiredService<IWorkflowExecutionRepository>();
        var production = await repository.FindByWorkflowExecutionIdAsync(executionId, CancellationToken.None);
        Assert.NotNull(production);
        Assert.Equal(ProductionState.Failed, production.State);
        Assert.False(production.Retryable);

        // The rejected step is permanently non-retryable: a subsequent retry attempt must be
        // rejected explicitly, not silently ignored.
        var retryDispatcher = new FakeWorkflowStepDispatcher();
        await using var retryScope = factory.Services.CreateAsyncScope();
        var retryCommand = CreateRetryCommand(retryScope, retryDispatcher);
        await Assert.ThrowsAsync<WorkflowStepNotRetryableException>(
            () => retryCommand.ExecuteAsync(productionId, executionId, stepId, ownerUserId, CancellationToken.None));
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task A_cancellation_that_commits_first_wins_and_a_late_decision_is_ignored()
    {
        await using var database = await fixture.CreateIsolatedDatabaseAsync();
        using var factory = new AutoCastWebApplicationFactory(database.ConnectionString);

        var (productionId, executionId, stepId, ownerUserId) = await SeedRunningStepAsync(factory);
        await RequestApprovalAsync(factory, executionId, stepId, ownerUserId);

        await using var cancelScope = factory.Services.CreateAsyncScope();
        await using var decisionScope = factory.Services.CreateAsyncScope();

        var cancelRepository = cancelScope.ServiceProvider.GetRequiredService<IWorkflowExecutionRepository>();
        var decisionRepository = decisionScope.ServiceProvider.GetRequiredService<IWorkflowExecutionRepository>();

        // Force both scopes to load the aggregate before either mutates/commits it, guaranteeing a
        // true concurrent race: the decision scope's DbContext keeps tracking this stale snapshot
        // even though ApprovalGateService.RecordDecisionAsync (below) reloads by the same execution
        // id - EF's identity map returns the already-tracked instance rather than fetching fresh data.
        await cancelRepository.FindByWorkflowExecutionIdAsync(executionId, CancellationToken.None);
        await decisionRepository.FindByWorkflowExecutionIdAsync(executionId, CancellationToken.None);

        var cancellationRegistry = cancelScope.ServiceProvider
            .GetRequiredService<IWorkflowExecutionCancellationRegistry>();
        var cancellationService = new WorkflowCancellationService(
            cancelRepository, cancellationRegistry, TimeProvider.System, NullLogger<WorkflowCancellationService>.Instance);
        await cancellationService.RequestCancellationAsync(executionId, CancellationToken.None);

        var dispatcher = new FakeWorkflowStepDispatcher();
        var decisionService = CreateService(decisionScope, dispatcher);
        var result = await decisionService.RecordDecisionAsync(
            executionId, stepId, approved: true, ownerUserId, "decision-late", reason: null, CancellationToken.None);

        Assert.Equal(ApprovalDecisionOutcome.NoLongerPending, result.Outcome);
        Assert.Empty(dispatcher.Dispatched);

        await using var verifyScope = factory.Services.CreateAsyncScope();
        var repository = verifyScope.ServiceProvider.GetRequiredService<IWorkflowExecutionRepository>();
        var production = await repository.FindByWorkflowExecutionIdAsync(executionId, CancellationToken.None);
        Assert.NotNull(production);
        var execution = production.GetWorkflow(executionId);
        Assert.Equal(WorkflowExecutionStatus.Cancelled, execution.Status);
    }

    private static ApprovalGateService CreateService(AsyncServiceScope scope, IWorkflowStepDispatcher dispatcher) =>
        new(
            scope.ServiceProvider.GetRequiredService<IWorkflowExecutionRepository>(),
            scope.ServiceProvider.GetRequiredService<IChannelRepository>(),
            dispatcher,
            TimeProvider.System,
            NullLogger<ApprovalGateService>.Instance);

    private static WorkflowStepRetryCommand CreateRetryCommand(AsyncServiceScope scope, IWorkflowStepDispatcher dispatcher) =>
        new(
            scope.ServiceProvider.GetRequiredService<IWorkflowExecutionRepository>(),
            scope.ServiceProvider.GetRequiredService<IChannelRepository>(),
            dispatcher,
            TimeProvider.System,
            NullLogger<WorkflowStepRetryCommand>.Instance);

    private static async Task RequestApprovalAsync(
        AutoCastWebApplicationFactory factory, Guid executionId, Guid stepId, string ownerUserId)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var service = CreateService(scope, new FakeWorkflowStepDispatcher());
        await service.RequestApprovalAsync(
            executionId, stepId, ApprovalGate.Topic, artifactVersion: 1, ownerUserId, CancellationToken.None);
    }

    private static async Task<(Guid ProductionId, Guid ExecutionId, Guid StepId, string OwnerUserId)> SeedRunningStepAsync(
        AutoCastWebApplicationFactory factory)
    {
        Guid productionId;
        Guid executionId;
        Guid stepId;
        string ownerUserId;
        await using (var seedScope = factory.Services.CreateAsyncScope())
        {
            var context = seedScope.ServiceProvider.GetRequiredService<AutoCastDbContext>();
            await context.Database.MigrateAsync();

            var user = new TestIdentityUserBuilder().Build();
            context.Users.Add(user);
            await context.SaveChangesAsync();

            var channel = DomainTestData.CreateChannel(user.Id);
            var idea = channel.AddIdea(
                "Test topic",
                "Test angle",
                "Test rationale",
                "Test audience",
                600,
                ContentIdeaProvenance.Manual("test"),
                DomainTestData.At(0));
            var production = channel.AcceptIdeaAndCreateProduction(idea.Id, DomainTestData.At(1));
            var execution = production.StartWorkflow(DomainTestData.At(2));
            var step = production.StartWorkflowStep(execution.Id, "generate-thumbnail", DomainTestData.At(3), null);

            context.Channels.Add(channel);
            await context.SaveChangesAsync();

            productionId = production.Id;
            executionId = execution.Id;
            stepId = step.Id;
            ownerUserId = user.Id;
        }

        return (productionId, executionId, stepId, ownerUserId);
    }
}
