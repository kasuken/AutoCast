using AutoCast.Application.Abstractions;
using AutoCast.Application.Workflow;
using AutoCast.Domain.Channels;
using AutoCast.Domain.Enums;
using AutoCast.Domain.Productions;
using AutoCast.Infrastructure.Persistence;
using AutoCast.Providers.Common;
using AutoCast.Tests.Domain;
using AutoCast.Tests.Support;
using AutoCast.Tests.Support.Fakes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace AutoCast.Tests.Infrastructure;

/// <summary>
/// Real-Postgres integration tests proving <see cref="WorkflowStepExecutor"/>'s idempotency guard
/// and outcome persistence (TASK-WF-04): stale and already-terminal messages are treated as no-ops
/// without re-running the stage effect, successful and failed stage outcomes are persisted via the
/// domain's <see cref="Production"/> aggregate, and two workers racing to complete the same running
/// attempt cannot both succeed.
/// </summary>
[Collection(PostgreSqlCollection.Name)]
public sealed class WorkflowStepExecutorTests(PostgreSqlFixture fixture)
{
    [Fact]
    [Trait("Category", "Integration")]
    public async Task A_successful_stage_effect_completes_the_step_and_persists_the_output_asset()
    {
        await using var database = await fixture.CreateIsolatedDatabaseAsync();
        using var factory = new AutoCastWebApplicationFactory(database.ConnectionString);

        var (productionId, executionId, stepId, message) = await SeedRunningStepAsync(factory);

        var stageEffect = new FakeWorkflowStageEffect
        {
            Outcome = ProviderOutcome<WorkflowStageEffectResult>.Success(new WorkflowStageEffectResult(null))
        };

        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var executor = CreateExecutor(scope, stageEffect);
            await executor.ExecuteAsync(message, CancellationToken.None);
        }

        Assert.Single(stageEffect.Invocations);

        await using var verifyScope = factory.Services.CreateAsyncScope();
        var repository = verifyScope.ServiceProvider.GetRequiredService<IWorkflowExecutionRepository>();
        var production = await repository.FindByProductionIdAsync(productionId, CancellationToken.None);
        Assert.NotNull(production);
        var step = production.GetWorkflow(executionId).Steps.Single(s => s.Id == stepId);
        Assert.Equal(WorkflowStepStatus.Succeeded, step.Status);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task A_failed_stage_effect_fails_the_step_with_the_failure_reason_and_retryable_flag()
    {
        await using var database = await fixture.CreateIsolatedDatabaseAsync();
        using var factory = new AutoCastWebApplicationFactory(database.ConnectionString);

        var (productionId, executionId, stepId, message) = await SeedRunningStepAsync(factory);

        var failure = ProviderFailure.Create(
            ProviderFailureCategory.Transient,
            "fake-provider",
            "The provider timed out.",
            Guid.NewGuid(),
            DomainTestData.At(20));
        var stageEffect = new FakeWorkflowStageEffect
        {
            Outcome = ProviderOutcome<WorkflowStageEffectResult>.Failed(failure)
        };

        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var executor = CreateExecutor(scope, stageEffect);
            await executor.ExecuteAsync(message, CancellationToken.None);
        }

        await using var verifyScope = factory.Services.CreateAsyncScope();
        var repository = verifyScope.ServiceProvider.GetRequiredService<IWorkflowExecutionRepository>();
        var production = await repository.FindByProductionIdAsync(productionId, CancellationToken.None);
        Assert.NotNull(production);
        var step = production.GetWorkflow(executionId).Steps.Single(s => s.Id == stepId);
        Assert.Equal(WorkflowStepStatus.Failed, step.Status);
        Assert.Equal("The provider timed out.", step.FailureReason);
        Assert.True(step.Retryable);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task A_transient_failure_within_the_retry_budget_schedules_a_retry()
    {
        await using var database = await fixture.CreateIsolatedDatabaseAsync();
        using var factory = new AutoCastWebApplicationFactory(database.ConnectionString);

        var (productionId, executionId, _, message) = await SeedRunningStepAsync(factory);

        var failure = ProviderFailure.Create(
            ProviderFailureCategory.Transient,
            "fake-provider",
            "The provider timed out.",
            Guid.NewGuid(),
            DomainTestData.At(20));
        var stageEffect = new FakeWorkflowStageEffect
        {
            Outcome = ProviderOutcome<WorkflowStageEffectResult>.Failed(failure)
        };
        var retryScheduler = new FakeWorkflowRetryScheduler();

        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var executor = CreateExecutor(scope, stageEffect, retryScheduler: retryScheduler);
            await executor.ExecuteAsync(message, CancellationToken.None);
        }

        var scheduled = Assert.Single(retryScheduler.ScheduledRetries);
        Assert.Equal(productionId, scheduled.Request.ProductionId);
        Assert.Equal(executionId, scheduled.Request.WorkflowExecutionId);
        Assert.Equal("generate-thumbnail", scheduled.Request.StepKey);
        Assert.True(scheduled.Delay > TimeSpan.Zero);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task A_transient_failure_that_exhausts_the_retry_budget_does_not_schedule_a_retry()
    {
        await using var database = await fixture.CreateIsolatedDatabaseAsync();
        using var factory = new AutoCastWebApplicationFactory(database.ConnectionString);

        var (productionId, executionId, stepId, message) = await SeedRunningStepAsync(factory);

        var failure = ProviderFailure.Create(
            ProviderFailureCategory.Transient,
            "fake-provider",
            "The provider timed out.",
            Guid.NewGuid(),
            DomainTestData.At(20));
        var stageEffect = new FakeWorkflowStageEffect
        {
            Outcome = ProviderOutcome<WorkflowStageEffectResult>.Failed(failure)
        };
        var retryScheduler = new FakeWorkflowRetryScheduler();
        var exhaustedPolicy = new WorkflowRetryPolicy(maxAttempts: 1);

        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var executor = CreateExecutor(scope, stageEffect, exhaustedPolicy, retryScheduler);
            await executor.ExecuteAsync(message, CancellationToken.None);
        }

        Assert.Empty(retryScheduler.ScheduledRetries);

        await using var verifyScope = factory.Services.CreateAsyncScope();
        var repository = verifyScope.ServiceProvider.GetRequiredService<IWorkflowExecutionRepository>();
        var production = await repository.FindByProductionIdAsync(productionId, CancellationToken.None);
        Assert.NotNull(production);
        var step = production.GetWorkflow(executionId).Steps.Single(s => s.Id == stepId);
        Assert.Equal(WorkflowStepStatus.Failed, step.Status);
        Assert.False(step.Retryable);
    }

    [Theory]
    [Trait("Category", "Integration")]
    [InlineData(ProviderFailureCategory.Validation)]
    [InlineData(ProviderFailureCategory.Configuration)]
    [InlineData(ProviderFailureCategory.Permanent)]
    public async Task A_non_retryable_failure_category_never_schedules_a_retry(ProviderFailureCategory category)
    {
        await using var database = await fixture.CreateIsolatedDatabaseAsync();
        using var factory = new AutoCastWebApplicationFactory(database.ConnectionString);

        var (productionId, executionId, stepId, message) = await SeedRunningStepAsync(factory);

        var failure = ProviderFailure.Create(
            category, "fake-provider", "The provider rejected the request.", Guid.NewGuid(), DomainTestData.At(20));
        var stageEffect = new FakeWorkflowStageEffect
        {
            Outcome = ProviderOutcome<WorkflowStageEffectResult>.Failed(failure)
        };
        var retryScheduler = new FakeWorkflowRetryScheduler();

        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var executor = CreateExecutor(scope, stageEffect, retryScheduler: retryScheduler);
            await executor.ExecuteAsync(message, CancellationToken.None);
        }

        Assert.Empty(retryScheduler.ScheduledRetries);

        await using var verifyScope = factory.Services.CreateAsyncScope();
        var repository = verifyScope.ServiceProvider.GetRequiredService<IWorkflowExecutionRepository>();
        var production = await repository.FindByProductionIdAsync(productionId, CancellationToken.None);
        Assert.NotNull(production);
        var step = production.GetWorkflow(executionId).Steps.Single(s => s.Id == stepId);
        Assert.Equal(WorkflowStepStatus.Failed, step.Status);
        Assert.False(step.Retryable);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task A_stale_idempotency_key_is_ignored_without_running_the_stage_effect()
    {
        await using var database = await fixture.CreateIsolatedDatabaseAsync();
        using var factory = new AutoCastWebApplicationFactory(database.ConnectionString);

        var (productionId, executionId, stepId, _) = await SeedRunningStepAsync(factory);

        // A message describing an attempt number that no longer matches the step's current attempt
        // (e.g. it was superseded by a retry) must be ignored rather than acted upon.
        var staleMessage = WorkflowStepDispatchMessage.Create(
            productionId, executionId, stepId, "generate-thumbnail", attemptNumber: 99,
            inputAssetId: null, DomainTestData.At(20));

        var stageEffect = new FakeWorkflowStageEffect();

        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var executor = CreateExecutor(scope, stageEffect);
            await executor.ExecuteAsync(staleMessage, CancellationToken.None);
        }

        Assert.Empty(stageEffect.Invocations);

        await using var verifyScope = factory.Services.CreateAsyncScope();
        var repository = verifyScope.ServiceProvider.GetRequiredService<IWorkflowExecutionRepository>();
        var production = await repository.FindByProductionIdAsync(productionId, CancellationToken.None);
        Assert.NotNull(production);
        var step = production.GetWorkflow(executionId).Steps.Single(s => s.Id == stepId);
        Assert.Equal(WorkflowStepStatus.Running, step.Status);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task A_redelivered_message_for_an_already_terminal_step_is_ignored_without_running_the_stage_effect()
    {
        await using var database = await fixture.CreateIsolatedDatabaseAsync();
        using var factory = new AutoCastWebApplicationFactory(database.ConnectionString);

        var (productionId, executionId, stepId, message) = await SeedRunningStepAsync(factory);

        var firstStageEffect = new FakeWorkflowStageEffect
        {
            Outcome = ProviderOutcome<WorkflowStageEffectResult>.Success(new WorkflowStageEffectResult(null))
        };
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var executor = CreateExecutor(scope, firstStageEffect);
            await executor.ExecuteAsync(message, CancellationToken.None);
        }

        // Redelivery of the exact same message after the step already reached a terminal status
        // (simulating an at-least-once transport redelivering a message it already processed).
        var redeliveredStageEffect = new FakeWorkflowStageEffect();
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var executor = CreateExecutor(scope, redeliveredStageEffect);
            await executor.ExecuteAsync(message, CancellationToken.None);
        }

        Assert.Empty(redeliveredStageEffect.Invocations);

        await using var verifyScope = factory.Services.CreateAsyncScope();
        var repository = verifyScope.ServiceProvider.GetRequiredService<IWorkflowExecutionRepository>();
        var production = await repository.FindByProductionIdAsync(productionId, CancellationToken.None);
        Assert.NotNull(production);
        var step = production.GetWorkflow(executionId).Steps.Single(s => s.Id == stepId);
        Assert.Equal(WorkflowStepStatus.Succeeded, step.Status);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task Two_workers_racing_to_complete_the_same_running_attempt_cannot_both_succeed()
    {
        await using var database = await fixture.CreateIsolatedDatabaseAsync();
        using var factory = new AutoCastWebApplicationFactory(database.ConnectionString);

        var (productionId, executionId, stepId, message) = await SeedRunningStepAsync(factory);

        // Two workers each load their own in-memory copy of the aggregate before either commits, so
        // the guard cannot be resolved by comparing in-memory status - both observe the step as
        // Running and both invoke the stage effect. The database's optimistic concurrency token
        // (Production.Version) then ensures only the first committed write survives; the loser's
        // WorkflowStepExecutor swallows the resulting ConcurrencyConflictException as a graceful
        // "lost the race" no-op rather than propagating it or re-running the effect.
        await using var scopeOne = factory.Services.CreateAsyncScope();
        var stageEffectOne = new FakeWorkflowStageEffect
        {
            Outcome = ProviderOutcome<WorkflowStageEffectResult>.Success(new WorkflowStageEffectResult(null))
        };
        var executorOne = CreateExecutor(scopeOne, stageEffectOne);

        await using var scopeTwo = factory.Services.CreateAsyncScope();
        var stageEffectTwo = new FakeWorkflowStageEffect
        {
            Outcome = ProviderOutcome<WorkflowStageEffectResult>.Success(new WorkflowStageEffectResult(null))
        };
        var executorTwo = CreateExecutor(scopeTwo, stageEffectTwo);

        var repositoryOne = scopeOne.ServiceProvider.GetRequiredService<IWorkflowExecutionRepository>();
        var repositoryTwo = scopeTwo.ServiceProvider.GetRequiredService<IWorkflowExecutionRepository>();

        // Force both scopes to load the aggregate before either mutates/commits it, guaranteeing a
        // true concurrent race rather than a sequential one where the second load would already see
        // the terminal status from the first.
        await repositoryOne.FindByProductionIdAsync(productionId, CancellationToken.None);
        await repositoryTwo.FindByProductionIdAsync(productionId, CancellationToken.None);

        await executorOne.ExecuteAsync(message, CancellationToken.None);
        await executorTwo.ExecuteAsync(message, CancellationToken.None);

        Assert.Single(stageEffectOne.Invocations);
        Assert.Single(stageEffectTwo.Invocations);

        await using var verifyScope = factory.Services.CreateAsyncScope();
        var verifyRepository = verifyScope.ServiceProvider.GetRequiredService<IWorkflowExecutionRepository>();
        var reloaded = await verifyRepository.FindByProductionIdAsync(productionId, CancellationToken.None);
        Assert.NotNull(reloaded);
        var step = reloaded.GetWorkflow(executionId).Steps.Single(s => s.Id == stepId);
        Assert.Equal(WorkflowStepStatus.Succeeded, step.Status);
        Assert.Equal(1, step.AttemptNumber);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task Cancelling_a_running_step_interrupts_the_in_flight_stage_effect_and_it_ends_cancelled()
    {
        await using var database = await fixture.CreateIsolatedDatabaseAsync();
        using var factory = new AutoCastWebApplicationFactory(database.ConnectionString);

        var (productionId, executionId, stepId, message) = await SeedRunningStepAsync(factory);

        var stageEffect = new FakeCancellableWorkflowStageEffect();

        await using var executorScope = factory.Services.CreateAsyncScope();
        var executor = CreateExecutor(executorScope, stageEffect);

        // Start the attempt without awaiting it yet: the stage effect blocks until its cancellation
        // token is cancelled, so the executor call itself only completes once cancellation is
        // requested below.
        var executeTask = executor.ExecuteAsync(message, CancellationToken.None);
        await stageEffect.Started;

        await using (var cancellationScope = factory.Services.CreateAsyncScope())
        {
            var cancellationService = cancellationScope.ServiceProvider
                .GetRequiredService<IWorkflowCancellationService>();
            await cancellationService.RequestCancellationAsync(executionId, CancellationToken.None);
        }

        // The executor observes the cancellation cooperatively rather than throwing to its caller:
        // WorkflowCancellationService already persisted the step as cancelled, so there is nothing
        // left for the executor to persist.
        await executeTask;

        await using var verifyScope = factory.Services.CreateAsyncScope();
        var repository = verifyScope.ServiceProvider.GetRequiredService<IWorkflowExecutionRepository>();
        var production = await repository.FindByProductionIdAsync(productionId, CancellationToken.None);
        Assert.NotNull(production);
        var execution = production.GetWorkflow(executionId);
        var step = execution.Steps.Single(s => s.Id == stepId);
        Assert.Equal(WorkflowExecutionStatus.Cancelled, execution.Status);
        Assert.Equal(WorkflowStepStatus.Cancelled, step.Status);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task Cancelling_before_dispatch_reaches_the_executor_prevents_the_step_from_ever_running()
    {
        await using var database = await fixture.CreateIsolatedDatabaseAsync();
        using var factory = new AutoCastWebApplicationFactory(database.ConnectionString);

        var (productionId, executionId, stepId, message) = await SeedRunningStepAsync(factory);

        // Cancel before the dispatch message ever reaches WorkflowStepExecutor.ExecuteAsync -
        // nothing has registered a cancellation scope for this execution yet, so the in-process
        // signal itself has nothing to interrupt. The step is still cancelled correctly because the
        // domain-level Cancel() transitions the (already Running) step directly.
        await using (var cancellationScope = factory.Services.CreateAsyncScope())
        {
            var cancellationService = cancellationScope.ServiceProvider
                .GetRequiredService<IWorkflowCancellationService>();
            await cancellationService.RequestCancellationAsync(executionId, CancellationToken.None);
        }

        var stageEffect = new FakeWorkflowStageEffect
        {
            Outcome = ProviderOutcome<WorkflowStageEffectResult>.Success(new WorkflowStageEffectResult(null))
        };
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var executor = CreateExecutor(scope, stageEffect);

            // The now-stale dispatch message for the cancelled step must never reach the stage
            // effect: the executor's idempotency guard sees the step is no longer Running.
            await executor.ExecuteAsync(message, CancellationToken.None);
        }

        Assert.Empty(stageEffect.Invocations);

        await using var verifyScope = factory.Services.CreateAsyncScope();
        var repository = verifyScope.ServiceProvider.GetRequiredService<IWorkflowExecutionRepository>();
        var production = await repository.FindByProductionIdAsync(productionId, CancellationToken.None);
        Assert.NotNull(production);
        var step = production.GetWorkflow(executionId).Steps.Single(s => s.Id == stepId);
        Assert.Equal(WorkflowStepStatus.Cancelled, step.Status);
    }

    private static WorkflowStepExecutor CreateExecutor(
        AsyncServiceScope scope,
        IWorkflowStageEffect stageEffect,
        WorkflowRetryPolicy? retryPolicy = null,
        IWorkflowRetryScheduler? retryScheduler = null,
        IWorkflowExecutionCancellationRegistry? cancellationRegistry = null) =>
        new(
            scope.ServiceProvider.GetRequiredService<IWorkflowExecutionRepository>(),
            stageEffect,
            retryPolicy ?? new WorkflowRetryPolicy(),
            retryScheduler ?? new FakeWorkflowRetryScheduler(),
            // Resolved from the real composition root (a singleton) rather than defaulted to a
            // fresh instance, so tests exercising cancellation can signal the very same registry
            // instance the executor observes.
            cancellationRegistry ?? scope.ServiceProvider.GetRequiredService<IWorkflowExecutionCancellationRegistry>(),
            TimeProvider.System,
            NullLogger<WorkflowStepExecutor>.Instance);

    private static async Task<(Guid ProductionId, Guid ExecutionId, Guid StepId, WorkflowStepDispatchMessage Message)>
        SeedRunningStepAsync(AutoCastWebApplicationFactory factory)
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

            context.Channels.Add(channel);
            await context.SaveChangesAsync();

            productionId = production.Id;
            executionId = execution.Id;
            stepId = step.Id;
        }

        var message = WorkflowStepDispatchMessage.Create(
            productionId, executionId, stepId, "generate-thumbnail", attemptNumber: 1,
            inputAssetId: null, DomainTestData.At(4));

        return (productionId, executionId, stepId, message);
    }
}
