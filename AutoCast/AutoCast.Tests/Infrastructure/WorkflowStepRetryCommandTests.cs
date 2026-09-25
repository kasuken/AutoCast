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
/// Real-Postgres integration tests proving <see cref="WorkflowStepRetryCommand"/>'s authorization,
/// retryability, and duplicate/concurrent-request handling (EPIC-WF TASK-WF-07).
/// </summary>
[Collection(PostgreSqlCollection.Name)]
public sealed class WorkflowStepRetryCommandTests(PostgreSqlFixture fixture)
{
    private const string OtherUserId = "someone-else";

    [Fact]
    [Trait("Category", "Integration")]
    public async Task Retrying_a_failed_retryable_step_persists_the_retry_and_dispatches_the_new_attempt()
    {
        await using var database = await fixture.CreateIsolatedDatabaseAsync();
        using var factory = new AutoCastWebApplicationFactory(database.ConnectionString);

        var (productionId, executionId, stepId, ownerUserId) = await SeedFailedRetryableStepAsync(factory);
        var dispatcher = new FakeWorkflowStepDispatcher();

        WorkflowStep retried;
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var command = CreateCommand(scope, dispatcher);
            retried = await command.ExecuteAsync(productionId, executionId, stepId, ownerUserId, CancellationToken.None);
        }

        Assert.Equal(2, retried.AttemptNumber);
        Assert.Equal(WorkflowStepStatus.Running, retried.Status);

        var dispatched = Assert.Single(dispatcher.Dispatched);
        Assert.Equal(productionId, dispatched.ProductionId);
        Assert.Equal(executionId, dispatched.WorkflowExecutionId);
        Assert.Equal(retried.Id, dispatched.WorkflowStepId);
        Assert.Equal(2, dispatched.AttemptNumber);

        await using var verifyScope = factory.Services.CreateAsyncScope();
        var repository = verifyScope.ServiceProvider.GetRequiredService<IWorkflowExecutionRepository>();
        var production = await repository.FindByProductionIdAsync(productionId, CancellationToken.None);
        Assert.NotNull(production);
        Assert.Equal(ProductionState.Idea, production.State);
        Assert.False(production.Retryable);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task Retrying_after_a_simulated_process_restart_behaves_the_same_as_a_fresh_retry()
    {
        await using var database = await fixture.CreateIsolatedDatabaseAsync();
        using var factory = new AutoCastWebApplicationFactory(database.ConnectionString);

        var (productionId, executionId, stepId, ownerUserId) = await SeedFailedRetryableStepAsync(factory);

        // Simulate the process restarting between the failure being persisted and the retry being
        // requested: a brand-new scope (and therefore a brand-new DbContext) reloads the production
        // from Postgres rather than reusing any in-memory state.
        var dispatcher = new FakeWorkflowStepDispatcher();
        await using var restartScope = factory.Services.CreateAsyncScope();
        var command = CreateCommand(restartScope, dispatcher);
        var retried = await command.ExecuteAsync(productionId, executionId, stepId, ownerUserId, CancellationToken.None);

        Assert.Equal(WorkflowStepStatus.Running, retried.Status);
        Assert.Single(dispatcher.Dispatched);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task Retrying_as_a_user_who_does_not_own_the_channel_is_rejected()
    {
        await using var database = await fixture.CreateIsolatedDatabaseAsync();
        using var factory = new AutoCastWebApplicationFactory(database.ConnectionString);

        var (productionId, executionId, stepId, _) = await SeedFailedRetryableStepAsync(factory);
        var dispatcher = new FakeWorkflowStepDispatcher();

        await using var scope = factory.Services.CreateAsyncScope();
        var command = CreateCommand(scope, dispatcher);

        await Assert.ThrowsAsync<UnauthorizedAccessException>(
            () => command.ExecuteAsync(productionId, executionId, stepId, OtherUserId, CancellationToken.None));

        Assert.Empty(dispatcher.Dispatched);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task Retrying_a_step_that_is_not_the_current_failed_retryable_step_is_rejected()
    {
        await using var database = await fixture.CreateIsolatedDatabaseAsync();
        using var factory = new AutoCastWebApplicationFactory(database.ConnectionString);

        // Seed a step that failed as non-retryable ("poison" work) rather than a retryable failure.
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
            production.FailWorkflowStep(execution.Id, step.Id, "Permanently invalid input.", retryable: false, DomainTestData.At(4));

            context.Channels.Add(channel);
            await context.SaveChangesAsync();

            productionId = production.Id;
            executionId = execution.Id;
            stepId = step.Id;
            ownerUserId = user.Id;
        }

        var dispatcher = new FakeWorkflowStepDispatcher();
        await using var scope = factory.Services.CreateAsyncScope();
        var command = CreateCommand(scope, dispatcher);

        await Assert.ThrowsAsync<WorkflowStepNotRetryableException>(
            () => command.ExecuteAsync(productionId, executionId, stepId, ownerUserId, CancellationToken.None));

        Assert.Empty(dispatcher.Dispatched);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task A_sequential_duplicate_retry_request_is_rejected_cleanly_without_double_dispatch()
    {
        await using var database = await fixture.CreateIsolatedDatabaseAsync();
        using var factory = new AutoCastWebApplicationFactory(database.ConnectionString);

        var (productionId, executionId, stepId, ownerUserId) = await SeedFailedRetryableStepAsync(factory);

        // The first request fully completes (persisted) before the second, duplicate request is
        // processed - it must observe the step is no longer the current failed step and reject
        // cleanly, not double-dispatch or throw an unhandled exception.
        var firstDispatcher = new FakeWorkflowStepDispatcher();
        await using (var firstScope = factory.Services.CreateAsyncScope())
        {
            var firstCommand = CreateCommand(firstScope, firstDispatcher);
            await firstCommand.ExecuteAsync(productionId, executionId, stepId, ownerUserId, CancellationToken.None);
        }

        Assert.Single(firstDispatcher.Dispatched);

        var secondDispatcher = new FakeWorkflowStepDispatcher();
        await using var secondScope = factory.Services.CreateAsyncScope();
        var secondCommand = CreateCommand(secondScope, secondDispatcher);

        await Assert.ThrowsAsync<WorkflowStepNotRetryableException>(
            () => secondCommand.ExecuteAsync(productionId, executionId, stepId, ownerUserId, CancellationToken.None));

        Assert.Empty(secondDispatcher.Dispatched);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task Two_concurrent_retry_requests_for_the_same_step_result_in_exactly_one_dispatch()
    {
        await using var database = await fixture.CreateIsolatedDatabaseAsync();
        using var factory = new AutoCastWebApplicationFactory(database.ConnectionString);

        var (productionId, executionId, stepId, ownerUserId) = await SeedFailedRetryableStepAsync(factory);

        var dispatcherOne = new FakeWorkflowStepDispatcher();
        var dispatcherTwo = new FakeWorkflowStepDispatcher();

        await using var scopeOne = factory.Services.CreateAsyncScope();
        await using var scopeTwo = factory.Services.CreateAsyncScope();

        var repositoryOne = scopeOne.ServiceProvider.GetRequiredService<IWorkflowExecutionRepository>();
        var repositoryTwo = scopeTwo.ServiceProvider.GetRequiredService<IWorkflowExecutionRepository>();

        // Force both scopes to load the aggregate before either mutates/commits it, guaranteeing a
        // true concurrent race rather than a sequential one where the second load would already see
        // the retried, no-longer-failed step.
        await repositoryOne.FindByProductionIdAsync(productionId, CancellationToken.None);
        await repositoryTwo.FindByProductionIdAsync(productionId, CancellationToken.None);

        var commandOne = CreateCommand(scopeOne, dispatcherOne);
        var commandTwo = CreateCommand(scopeTwo, dispatcherTwo);

        var winner = await commandOne.ExecuteAsync(productionId, executionId, stepId, ownerUserId, CancellationToken.None);
        Assert.Single(dispatcherOne.Dispatched);

        await Assert.ThrowsAsync<ConcurrencyConflictException>(
            () => commandTwo.ExecuteAsync(productionId, executionId, stepId, ownerUserId, CancellationToken.None));
        Assert.Empty(dispatcherTwo.Dispatched);

        await using var verifyScope = factory.Services.CreateAsyncScope();
        var verifyRepository = verifyScope.ServiceProvider.GetRequiredService<IWorkflowExecutionRepository>();
        var production = await verifyRepository.FindByProductionIdAsync(productionId, CancellationToken.None);
        Assert.NotNull(production);
        var execution = production.GetWorkflow(executionId);
        // Only the winner's retry attempt exists - the loser never persisted a second attempt.
        Assert.Single(execution.Steps, s => s.AttemptNumber == 2);
        Assert.Equal(winner.Id, execution.Steps.Single(s => s.AttemptNumber == 2).Id);
    }

    private static WorkflowStepRetryCommand CreateCommand(AsyncServiceScope scope, IWorkflowStepDispatcher dispatcher) =>
        new(
            scope.ServiceProvider.GetRequiredService<IWorkflowExecutionRepository>(),
            scope.ServiceProvider.GetRequiredService<IChannelRepository>(),
            dispatcher,
            TimeProvider.System,
            NullLogger<WorkflowStepRetryCommand>.Instance);

    private static async Task<(Guid ProductionId, Guid ExecutionId, Guid StepId, string OwnerUserId)> SeedFailedRetryableStepAsync(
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
            production.FailWorkflowStep(execution.Id, step.Id, "The provider timed out.", retryable: true, DomainTestData.At(4));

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
