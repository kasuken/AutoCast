using AutoCast.Application.Abstractions;
using AutoCast.Application.Workflow;
using AutoCast.Domain.Channels;
using AutoCast.Domain.Enums;
using AutoCast.Infrastructure.Persistence;
using AutoCast.Tests.Domain;
using AutoCast.Tests.Support;
using AutoCast.Tests.Support.Fakes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace AutoCast.Tests.Infrastructure;

/// <summary>
/// Real-Postgres integration tests proving <see cref="WorkflowRetryProcessor"/>'s redispatch
/// behavior (TASK-WF-05) and its explicit refusal to schedule work for a cancelled workflow
/// execution (TASK-WF-06).
/// </summary>
[Collection(PostgreSqlCollection.Name)]
public sealed class WorkflowRetryProcessorTests(PostgreSqlFixture fixture)
{
    [Fact]
    [Trait("Category", "Integration")]
    public async Task Processing_a_retry_for_a_retryable_failed_step_starts_the_next_attempt_and_redispatches_it()
    {
        await using var database = await fixture.CreateIsolatedDatabaseAsync();
        using var factory = new AutoCastWebApplicationFactory(database.ConnectionString);

        var (productionId, executionId, _) = await SeedFailedRetryableStepAsync(factory);
        var request = WorkflowRetryRequest.Create(productionId, executionId, "generate-thumbnail", null);
        var dispatcher = new FakeWorkflowStepDispatcher();

        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var processor = CreateProcessor(scope, dispatcher);
            await processor.ProcessRetryAsync(request);
        }

        var dispatched = Assert.Single(dispatcher.Dispatched);
        Assert.Equal(productionId, dispatched.ProductionId);
        Assert.Equal(executionId, dispatched.WorkflowExecutionId);
        Assert.Equal("generate-thumbnail", dispatched.StepKey);
        Assert.Equal(2, dispatched.AttemptNumber);

        await using var verifyScope = factory.Services.CreateAsyncScope();
        var repository = verifyScope.ServiceProvider.GetRequiredService<IWorkflowExecutionRepository>();
        var production = await repository.FindByProductionIdAsync(productionId, CancellationToken.None);
        Assert.NotNull(production);
        var execution = production.GetWorkflow(executionId);
        var retryStep = execution.Steps.Single(s => s.AttemptNumber == 2);
        Assert.Equal(WorkflowStepStatus.Running, retryStep.Status);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task Processing_a_retry_for_a_cancelled_execution_does_not_dispatch_or_change_step_status()
    {
        await using var database = await fixture.CreateIsolatedDatabaseAsync();
        using var factory = new AutoCastWebApplicationFactory(database.ConnectionString);

        var (productionId, executionId, _) = await SeedFailedRetryableStepAsync(factory);

        await using (var cancelScope = factory.Services.CreateAsyncScope())
        {
            var cancellationService = cancelScope.ServiceProvider
                .GetRequiredService<IWorkflowCancellationService>();
            await cancellationService.RequestCancellationAsync(executionId, CancellationToken.None);
        }

        var request = WorkflowRetryRequest.Create(productionId, executionId, "generate-thumbnail", null);
        var dispatcher = new FakeWorkflowStepDispatcher();

        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var processor = CreateProcessor(scope, dispatcher);
            await processor.ProcessRetryAsync(request);
        }

        Assert.Empty(dispatcher.Dispatched);

        await using var verifyScope = factory.Services.CreateAsyncScope();
        var repository = verifyScope.ServiceProvider.GetRequiredService<IWorkflowExecutionRepository>();
        var production = await repository.FindByProductionIdAsync(productionId, CancellationToken.None);
        Assert.NotNull(production);
        var execution = production.GetWorkflow(executionId);
        Assert.Equal(WorkflowExecutionStatus.Cancelled, execution.Status);
        // No second attempt was ever started for the cancelled execution.
        Assert.DoesNotContain(execution.Steps, s => s.AttemptNumber == 2);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task Processing_a_stale_retry_for_a_production_that_already_progressed_is_a_no_op()
    {
        await using var database = await fixture.CreateIsolatedDatabaseAsync();
        using var factory = new AutoCastWebApplicationFactory(database.ConnectionString);

        var (productionId, executionId, _) = await SeedFailedRetryableStepAsync(factory);
        var request = WorkflowRetryRequest.Create(productionId, executionId, "generate-thumbnail", null);

        // A first delivery of the retry already started (and, for this test, completed) the next
        // attempt before a redelivered/duplicate scheduled-retry invocation is processed.
        await using (var firstScope = factory.Services.CreateAsyncScope())
        {
            var processor = CreateProcessor(firstScope, new FakeWorkflowStepDispatcher());
            await processor.ProcessRetryAsync(request);
        }

        var duplicateDispatcher = new FakeWorkflowStepDispatcher();
        await using (var duplicateScope = factory.Services.CreateAsyncScope())
        {
            var processor = CreateProcessor(duplicateScope, duplicateDispatcher);

            // The domain rejects starting a second "next attempt" for the same failed step once the
            // first retry already moved it out of the Failed state; WorkflowRetryProcessor treats
            // that DomainRuleViolationException as an already-handled no-op.
            await processor.ProcessRetryAsync(request);
        }

        Assert.Empty(duplicateDispatcher.Dispatched);
    }

    private static WorkflowRetryProcessor CreateProcessor(AsyncServiceScope scope, IWorkflowStepDispatcher dispatcher) =>
        new(
            scope.ServiceProvider.GetRequiredService<IWorkflowExecutionRepository>(),
            dispatcher,
            TimeProvider.System,
            NullLogger<WorkflowRetryProcessor>.Instance);

    private static async Task<(Guid ProductionId, Guid ExecutionId, Guid StepId)> SeedFailedRetryableStepAsync(
        AutoCastWebApplicationFactory factory)
    {
        Guid productionId;
        Guid executionId;
        Guid stepId;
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
            production.FailWorkflowStep(execution.Id, step.Id, "The provider timed out.", retryable: true, DomainTestData.At(4));

            context.Channels.Add(channel);
            await context.SaveChangesAsync();

            productionId = production.Id;
            executionId = execution.Id;
            stepId = step.Id;
        }

        return (productionId, executionId, stepId);
    }
}
