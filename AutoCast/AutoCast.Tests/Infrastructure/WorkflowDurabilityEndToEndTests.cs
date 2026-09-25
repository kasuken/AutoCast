using AutoCast.Application.Abstractions;
using AutoCast.Application.Workflow;
using AutoCast.Domain.Channels;
using AutoCast.Domain.Enums;
using AutoCast.Domain.Productions;
using AutoCast.Infrastructure.Persistence;
using AutoCast.Infrastructure.Workflow;
using AutoCast.Providers.Common;
using AutoCast.Tests.Domain;
using AutoCast.Tests.Support;
using AutoCast.Tests.Support.Fakes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace AutoCast.Tests.Infrastructure;

/// <summary>
/// Dedicated real-Postgres, real-in-process-dispatcher end-to-end tests exercising the full
/// EPIC-WF durable workflow runtime together (TASK-WF-10): restart survival, duplicate delivery,
/// concurrent execution, bounded retry (including "poison work"), approval pause/resume, and
/// cancellation - all driven exclusively by <see cref="ScriptedWorkflowStageEffect"/> and the
/// in-process dispatch transport, with no live external provider and no live Azure Service Bus.
/// </summary>
/// <remarks>
/// A "multi-step production pipeline" is modeled here as multiple sequential
/// <see cref="WorkflowExecution"/>s owned by the same <see cref="Production"/> - one per pipeline
/// stage - rather than as multiple step keys chained within a single execution. This mirrors how
/// TASK-WF-01..03's own <c>EfWorkflowExecutionRepositoryTests</c> models separate pipeline stages,
/// and is required by a domain invariant: <see cref="WorkflowExecution.CompleteStep"/> flips an
/// execution to <see cref="WorkflowExecutionStatus.Completed"/> as soon as every step key ever
/// started within it has succeeded, so starting a second step key only after the first completes
/// would prematurely auto-complete the execution and then reject the second <c>StartStep</c> call.
/// </remarks>
[Collection(PostgreSqlCollection.Name)]
public sealed class WorkflowDurabilityEndToEndTests(PostgreSqlFixture fixture)
{
    [Fact]
    [Trait("Category", "Integration")]
    public async Task A_full_multi_stage_pipeline_completes_end_to_end()
    {
        await using var database = await fixture.CreateIsolatedDatabaseAsync();
        using var factory = new AutoCastWebApplicationFactory(database.ConnectionString);

        var (productionId, _) = await SeedProductionAsync(factory);
        var stageEffect = new ScriptedWorkflowStageEffect();

        foreach (var (stepKey, minute) in new[] { ("research-topic", 10), ("generate-script", 20), ("generate-thumbnail", 30) })
        {
            var (executionId, stepId, message) = await StartWorkflowStepAsync(
                factory, productionId, stepKey, DomainTestData.At(minute));

            await using var scope = factory.Services.CreateAsyncScope();
            var executor = CreateExecutor(scope, stageEffect);
            await executor.ExecuteAsync(message, CancellationToken.None);

            await using var verifyScope = factory.Services.CreateAsyncScope();
            var repository = verifyScope.ServiceProvider.GetRequiredService<IWorkflowExecutionRepository>();
            var production = await repository.FindByProductionIdAsync(productionId, CancellationToken.None);
            Assert.NotNull(production);
            var execution = production.GetWorkflow(executionId);
            Assert.Equal(WorkflowExecutionStatus.Completed, execution.Status);
            var step = execution.Steps.Single(candidate => candidate.Id == stepId);
            Assert.Equal(WorkflowStepStatus.Succeeded, step.Status);
            Assert.NotNull(step.StartedAtUtc);
            Assert.NotNull(step.CompletedAtUtc);
        }

        Assert.Equal(1, stageEffect.InvocationCountFor("research-topic"));
        Assert.Equal(1, stageEffect.InvocationCountFor("generate-script"));
        Assert.Equal(1, stageEffect.InvocationCountFor("generate-thumbnail"));
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task Reloading_from_a_fresh_repository_after_a_simulated_restart_continues_the_pipeline_without_lost_state()
    {
        await using var database = await fixture.CreateIsolatedDatabaseAsync();
        using var factory = new AutoCastWebApplicationFactory(database.ConnectionString);

        var (productionId, _) = await SeedProductionAsync(factory);
        var stageEffect = new ScriptedWorkflowStageEffect();

        var (firstExecutionId, firstStepId, firstMessage) = await StartWorkflowStepAsync(
            factory, productionId, "research-topic", DomainTestData.At(10));

        // "Pre-restart" worker: completes the first stage and then goes away, taking its scope
        // (and DbContext) with it.
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var executor = CreateExecutor(scope, stageEffect);
            await executor.ExecuteAsync(firstMessage, CancellationToken.None);
        }

        // Simulated process restart: a brand-new scope (and therefore a brand-new DbContext and
        // IWorkflowExecutionRepository instance) reloads the production from Postgres rather than
        // reusing any in-memory state left over from the "pre-restart" worker above.
        await using var restartScope = factory.Services.CreateAsyncScope();
        var restartRepository = restartScope.ServiceProvider.GetRequiredService<IWorkflowExecutionRepository>();
        var reloaded = await restartRepository.FindByProductionIdAsync(productionId, CancellationToken.None);
        Assert.NotNull(reloaded);
        var firstExecution = reloaded.GetWorkflow(firstExecutionId);
        Assert.Equal(WorkflowExecutionStatus.Completed, firstExecution.Status);
        Assert.Equal(WorkflowStepStatus.Succeeded, firstExecution.Steps.Single(s => s.Id == firstStepId).Status);

        // Continue the pipeline against the reloaded state: nothing about the second stage depends
        // on any in-memory artifact from before the restart.
        var (secondExecutionId, secondStepId, secondMessage) = await StartWorkflowStepAsync(
            factory, productionId, "generate-script", DomainTestData.At(20));
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var executor = CreateExecutor(scope, stageEffect);
            await executor.ExecuteAsync(secondMessage, CancellationToken.None);
        }

        await using var verifyScope = factory.Services.CreateAsyncScope();
        var verifyRepository = verifyScope.ServiceProvider.GetRequiredService<IWorkflowExecutionRepository>();
        var final = await verifyRepository.FindByProductionIdAsync(productionId, CancellationToken.None);
        Assert.NotNull(final);
        var secondExecution = final.GetWorkflow(secondExecutionId);
        Assert.Equal(WorkflowExecutionStatus.Completed, secondExecution.Status);
        Assert.Equal(WorkflowStepStatus.Succeeded, secondExecution.Steps.Single(s => s.Id == secondStepId).Status);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task Duplicate_dispatch_of_the_same_message_never_runs_the_stage_effect_twice()
    {
        await using var database = await fixture.CreateIsolatedDatabaseAsync();
        using var factory = new AutoCastWebApplicationFactory(database.ConnectionString);

        var (productionId, _) = await SeedProductionAsync(factory);
        var (executionId, stepId, message) = await StartWorkflowStepAsync(
            factory, productionId, "generate-voiceover", DomainTestData.At(10));

        var stageEffect = new ScriptedWorkflowStageEffect();
        await using var executorScope = factory.Services.CreateAsyncScope();
        var executor = CreateExecutor(executorScope, stageEffect);

        var queue = new InProcessWorkflowStepDispatchQueue();
        var dispatcher = new InProcessWorkflowStepDispatcher(queue, NullLogger<InProcessWorkflowStepDispatcher>.Instance);
        using var processor = new InProcessWorkflowStepDispatchProcessor(
            queue, CreateScopeFactory(executor), NullLogger<InProcessWorkflowStepDispatchProcessor>.Instance);

        // Dispatch the identical attempt twice - e.g. a retried publish after an ambiguous
        // transport acknowledgement - before the processor ever starts draining the queue.
        await dispatcher.DispatchAsync(message, CancellationToken.None);
        await dispatcher.DispatchAsync(message, CancellationToken.None);

        await processor.StartAsync(CancellationToken.None);
        await WaitUntilAsync(() => stageEffect.InvocationCountFor("generate-voiceover") >= 1);
        await Task.Delay(50); // Give a duplicate delivery, if any, a chance to arrive.
        await processor.StopAsync(CancellationToken.None);

        Assert.Equal(1, stageEffect.InvocationCountFor("generate-voiceover"));

        await using var verifyScope = factory.Services.CreateAsyncScope();
        var repository = verifyScope.ServiceProvider.GetRequiredService<IWorkflowExecutionRepository>();
        var production = await repository.FindByProductionIdAsync(productionId, CancellationToken.None);
        Assert.NotNull(production);
        var step = production.GetWorkflow(executionId).Steps.Single(s => s.Id == stepId);
        Assert.Equal(WorkflowStepStatus.Succeeded, step.Status);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task Two_workers_racing_on_the_same_step_attempt_end_to_end_only_one_wins()
    {
        await using var database = await fixture.CreateIsolatedDatabaseAsync();
        using var factory = new AutoCastWebApplicationFactory(database.ConnectionString);

        var (productionId, _) = await SeedProductionAsync(factory);
        var (executionId, stepId, message) = await StartWorkflowStepAsync(
            factory, productionId, "generate-thumbnail", DomainTestData.At(10));

        await using var scopeOne = factory.Services.CreateAsyncScope();
        var stageEffectOne = new ScriptedWorkflowStageEffect();
        var executorOne = CreateExecutor(scopeOne, stageEffectOne);

        await using var scopeTwo = factory.Services.CreateAsyncScope();
        var stageEffectTwo = new ScriptedWorkflowStageEffect();
        var executorTwo = CreateExecutor(scopeTwo, stageEffectTwo);

        var repositoryOne = scopeOne.ServiceProvider.GetRequiredService<IWorkflowExecutionRepository>();
        var repositoryTwo = scopeTwo.ServiceProvider.GetRequiredService<IWorkflowExecutionRepository>();

        // Force both scopes to load the aggregate before either mutates/commits it, guaranteeing a
        // true concurrent race rather than a sequential one where the second load would already
        // observe the terminal status left by the first.
        await repositoryOne.FindByProductionIdAsync(productionId, CancellationToken.None);
        await repositoryTwo.FindByProductionIdAsync(productionId, CancellationToken.None);

        await executorOne.ExecuteAsync(message, CancellationToken.None);
        await executorTwo.ExecuteAsync(message, CancellationToken.None);

        // Both workers ran the (idempotent, side-effect-free) stage effect - the concurrency
        // control lives at the persistence layer, not in an in-memory guard.
        Assert.Equal(1, stageEffectOne.InvocationCountFor("generate-thumbnail"));
        Assert.Equal(1, stageEffectTwo.InvocationCountFor("generate-thumbnail"));

        await using var verifyScope = factory.Services.CreateAsyncScope();
        var repository = verifyScope.ServiceProvider.GetRequiredService<IWorkflowExecutionRepository>();
        var production = await repository.FindByProductionIdAsync(productionId, CancellationToken.None);
        Assert.NotNull(production);
        var step = production.GetWorkflow(executionId).Steps.Single(s => s.Id == stepId);
        Assert.Equal(WorkflowStepStatus.Succeeded, step.Status);
        Assert.Equal(1, step.AttemptNumber);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task A_step_that_fails_transiently_twice_then_succeeds_retries_with_increasing_backoff_and_completes()
    {
        await using var database = await fixture.CreateIsolatedDatabaseAsync();
        using var factory = new AutoCastWebApplicationFactory(database.ConnectionString);

        var (productionId, _) = await SeedProductionAsync(factory);
        var (executionId, stepId, message) = await StartWorkflowStepAsync(
            factory, productionId, "generate-thumbnail", DomainTestData.At(10));

        const string stepKey = "generate-thumbnail";
        var stageEffect = new ScriptedWorkflowStageEffect();
        stageEffect.Script(stepKey, (invocationNumber, _) => invocationNumber < 3
            ? ProviderOutcome<WorkflowStageEffectResult>.Failed(ProviderFailure.Create(
                ProviderFailureCategory.Transient,
                "fake-provider",
                $"Transient failure on attempt {invocationNumber}.",
                Guid.NewGuid(),
                DomainTestData.At(10 + invocationNumber)))
            : ProviderOutcome<WorkflowStageEffectResult>.Success(new WorkflowStageEffectResult(null)));

        // A fast, deterministic policy (no jitter, a tiny base delay) lets the test assert on
        // exact, strictly increasing backoff values without waiting on real time.
        var retryPolicy = new WorkflowRetryPolicy(backoffBase: TimeSpan.FromMilliseconds(1), jitter: delay => delay);
        var retryScheduler = new FakeWorkflowRetryScheduler();
        var dispatcher = new FakeWorkflowStepDispatcher();

        WorkflowStepDispatchMessage currentMessage = message;
        for (var attempt = 1; attempt <= 3; attempt++)
        {
            await using var scope = factory.Services.CreateAsyncScope();
            var executor = CreateExecutor(scope, stageEffect, retryPolicy, retryScheduler);
            await executor.ExecuteAsync(currentMessage, CancellationToken.None);

            if (attempt == 3)
            {
                break;
            }

            // Manually simulate Hangfire firing the scheduled retry job: drive the same
            // WorkflowRetryProcessor a real orchestrator would use, against the real repository.
            var scheduled = retryScheduler.ScheduledRetries[attempt - 1];
            await using var retryScope = factory.Services.CreateAsyncScope();
            var retryProcessor = new WorkflowRetryProcessor(
                retryScope.ServiceProvider.GetRequiredService<IWorkflowExecutionRepository>(),
                dispatcher,
                TimeProvider.System,
                NullLogger<WorkflowRetryProcessor>.Instance);
            await retryProcessor.ProcessRetryAsync(scheduled.Request);
            currentMessage = dispatcher.Dispatched[^1];
        }

        Assert.Equal(3, stageEffect.InvocationCountFor(stepKey));
        Assert.Equal(2, retryScheduler.ScheduledRetries.Count);
        Assert.True(retryScheduler.ScheduledRetries[1].Delay > retryScheduler.ScheduledRetries[0].Delay);

        await using var verifyScope = factory.Services.CreateAsyncScope();
        var repository = verifyScope.ServiceProvider.GetRequiredService<IWorkflowExecutionRepository>();
        var production = await repository.FindByProductionIdAsync(productionId, CancellationToken.None);
        Assert.NotNull(production);
        var execution = production.GetWorkflow(executionId);
        Assert.Equal(WorkflowExecutionStatus.Completed, execution.Status);
        var finalStep = execution.Steps.Where(s => s.Key == stepKey).OrderByDescending(s => s.AttemptNumber).First();
        Assert.Equal(WorkflowStepStatus.Succeeded, finalStep.Status);
        Assert.Equal(3, finalStep.AttemptNumber);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task A_step_that_keeps_failing_transiently_becomes_permanently_failed_and_non_retryable()
    {
        await using var database = await fixture.CreateIsolatedDatabaseAsync();
        using var factory = new AutoCastWebApplicationFactory(database.ConnectionString);

        var (productionId, _) = await SeedProductionAsync(factory);
        var (executionId, stepId, message) = await StartWorkflowStepAsync(
            factory, productionId, "generate-thumbnail", DomainTestData.At(10));

        const string stepKey = "generate-thumbnail";
        var stageEffect = new ScriptedWorkflowStageEffect();
        stageEffect.Script(stepKey, (invocationNumber, _) => ProviderOutcome<WorkflowStageEffectResult>.Failed(
            ProviderFailure.Create(
                ProviderFailureCategory.Transient,
                "fake-provider",
                $"Transient failure on attempt {invocationNumber}.",
                Guid.NewGuid(),
                DomainTestData.At(10 + invocationNumber))));

        // A tight attempt budget makes this "poison work" scenario terminal quickly: the second
        // failure exhausts the budget rather than scheduling a third attempt.
        var retryPolicy = new WorkflowRetryPolicy(
            maxAttempts: 2, backoffBase: TimeSpan.FromMilliseconds(1), jitter: delay => delay);
        var retryScheduler = new FakeWorkflowRetryScheduler();
        var dispatcher = new FakeWorkflowStepDispatcher();

        WorkflowStepDispatchMessage currentMessage = message;
        for (var attempt = 1; attempt <= 2; attempt++)
        {
            await using var scope = factory.Services.CreateAsyncScope();
            var executor = CreateExecutor(scope, stageEffect, retryPolicy, retryScheduler);
            await executor.ExecuteAsync(currentMessage, CancellationToken.None);

            if (attempt == 2)
            {
                break;
            }

            var scheduled = Assert.Single(retryScheduler.ScheduledRetries);
            await using var retryScope = factory.Services.CreateAsyncScope();
            var retryProcessor = new WorkflowRetryProcessor(
                retryScope.ServiceProvider.GetRequiredService<IWorkflowExecutionRepository>(),
                dispatcher,
                TimeProvider.System,
                NullLogger<WorkflowRetryProcessor>.Instance);
            await retryProcessor.ProcessRetryAsync(scheduled.Request);
            currentMessage = dispatcher.Dispatched[^1];
        }

        // Only the first failure (attempt 1 of a 2-attempt budget) was ever scheduled for retry -
        // the second failure exhausted the budget and never scheduled a third attempt.
        Assert.Single(retryScheduler.ScheduledRetries);
        Assert.Equal(2, stageEffect.InvocationCountFor(stepKey));

        await using var verifyScope = factory.Services.CreateAsyncScope();
        var repository = verifyScope.ServiceProvider.GetRequiredService<IWorkflowExecutionRepository>();
        var production = await repository.FindByProductionIdAsync(productionId, CancellationToken.None);
        Assert.NotNull(production);
        var finalStep = production.GetWorkflow(executionId).Steps
            .Where(s => s.Key == stepKey)
            .OrderByDescending(s => s.AttemptNumber)
            .First();
        Assert.Equal(WorkflowStepStatus.Failed, finalStep.Status);
        Assert.False(finalStep.Retryable);
        Assert.Equal("Transient failure on attempt 2.", finalStep.FailureReason);
        Assert.NotNull(finalStep.CompletedAtUtc);
        Assert.Equal(ProductionState.Failed, production.State);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task A_step_waiting_for_approval_schedules_no_further_work_until_an_explicit_decision_then_resumes_to_completion()
    {
        await using var database = await fixture.CreateIsolatedDatabaseAsync();
        using var factory = new AutoCastWebApplicationFactory(database.ConnectionString);

        var (productionId, ownerUserId) = await SeedProductionAsync(factory);
        var (executionId, stepId, _) = await StartWorkflowStepAsync(
            factory, productionId, "review-topic", DomainTestData.At(10));

        var stageEffect = new ScriptedWorkflowStageEffect();

        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var approvalGate = CreateApprovalGateService(scope, new FakeWorkflowStepDispatcher());
            await approvalGate.RequestApprovalAsync(
                executionId, stepId, ApprovalGate.Topic, artifactVersion: 1, ownerUserId, CancellationToken.None);
        }

        // No downstream work is scheduled while the step is paused: nothing has invoked the stage
        // effect, and reloading confirms the pause survives independently of any in-memory state.
        Assert.Empty(stageEffect.Invocations);
        await using (var pausedScope = factory.Services.CreateAsyncScope())
        {
            var pausedRepository = pausedScope.ServiceProvider.GetRequiredService<IWorkflowExecutionRepository>();
            var paused = await pausedRepository.FindByProductionIdAsync(productionId, CancellationToken.None);
            Assert.NotNull(paused);
            Assert.Equal(WorkflowExecutionStatus.WaitingForApproval, paused.GetWorkflow(executionId).Status);
        }

        // An operator makes the explicit decision that unblocks the stuck production (the WF-08
        // manual-recovery flow), which resumes the step and re-dispatches it via the same path a
        // fresh attempt would take (TASK-WF-04/06 idempotency and cancellation both still apply).
        var resumeDispatcher = new FakeWorkflowStepDispatcher();
        ApprovalDecisionResult decision;
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var approvalGate = CreateApprovalGateService(scope, resumeDispatcher);
            decision = await approvalGate.RecordDecisionAsync(
                executionId, stepId, approved: true, ownerUserId, "operator-decision-1", reason: null, CancellationToken.None);
        }

        Assert.Equal(ApprovalDecisionOutcome.Approved, decision.Outcome);
        var resumedMessage = Assert.Single(resumeDispatcher.Dispatched);

        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var executor = CreateExecutor(scope, stageEffect);
            await executor.ExecuteAsync(resumedMessage, CancellationToken.None);
        }

        Assert.Equal(1, stageEffect.InvocationCountFor("review-topic"));

        await using var verifyScope = factory.Services.CreateAsyncScope();
        var repository = verifyScope.ServiceProvider.GetRequiredService<IWorkflowExecutionRepository>();
        var production = await repository.FindByProductionIdAsync(productionId, CancellationToken.None);
        Assert.NotNull(production);
        var execution = production.GetWorkflow(executionId);
        Assert.Equal(WorkflowExecutionStatus.Completed, execution.Status);
        Assert.Equal(WorkflowStepStatus.Succeeded, execution.Steps.Single(s => s.Id == stepId).Status);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task Cancelling_a_running_step_interrupts_it_and_no_further_step_ever_runs()
    {
        await using var database = await fixture.CreateIsolatedDatabaseAsync();
        using var factory = new AutoCastWebApplicationFactory(database.ConnectionString);

        var (productionId, _) = await SeedProductionAsync(factory);
        var (executionId, stepId, message) = await StartWorkflowStepAsync(
            factory, productionId, "render-video", DomainTestData.At(10));

        var stageEffect = new FakeCancellableWorkflowStageEffect();
        await using var executorScope = factory.Services.CreateAsyncScope();
        var executor = CreateExecutor(executorScope, stageEffect);

        var executeTask = executor.ExecuteAsync(message, CancellationToken.None);
        await stageEffect.Started;

        await using (var cancellationScope = factory.Services.CreateAsyncScope())
        {
            var cancellationService = cancellationScope.ServiceProvider
                .GetRequiredService<IWorkflowCancellationService>();
            await cancellationService.RequestCancellationAsync(executionId, CancellationToken.None);
        }

        await executeTask;

        await using var verifyScope = factory.Services.CreateAsyncScope();
        var repository = verifyScope.ServiceProvider.GetRequiredService<IWorkflowExecutionRepository>();
        var production = await repository.FindByProductionIdAsync(productionId, CancellationToken.None);
        Assert.NotNull(production);
        var execution = production.GetWorkflow(executionId);
        var step = execution.Steps.Single(s => s.Id == stepId);
        Assert.Equal(WorkflowExecutionStatus.Cancelled, execution.Status);
        Assert.Equal(WorkflowStepStatus.Cancelled, step.Status);
        Assert.NotNull(step.CompletedAtUtc);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task Cancelling_before_dispatch_reaches_the_executor_prevents_the_step_from_ever_running()
    {
        await using var database = await fixture.CreateIsolatedDatabaseAsync();
        using var factory = new AutoCastWebApplicationFactory(database.ConnectionString);

        var (productionId, _) = await SeedProductionAsync(factory);
        var (executionId, stepId, message) = await StartWorkflowStepAsync(
            factory, productionId, "publish-metadata", DomainTestData.At(10));

        // Cancel while the message is merely queued/about to be dispatched - no worker has ever
        // touched it, so there is no in-flight stage effect to interrupt.
        await using (var cancellationScope = factory.Services.CreateAsyncScope())
        {
            var cancellationService = cancellationScope.ServiceProvider
                .GetRequiredService<IWorkflowCancellationService>();
            await cancellationService.RequestCancellationAsync(executionId, CancellationToken.None);
        }

        var stageEffect = new ScriptedWorkflowStageEffect();
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var executor = CreateExecutor(scope, stageEffect);
            await executor.ExecuteAsync(message, CancellationToken.None);
        }

        Assert.Empty(stageEffect.Invocations);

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
    public async Task An_operator_can_manually_retry_a_stuck_failed_step_instead_of_waiting_for_the_scheduled_retry()
    {
        await using var database = await fixture.CreateIsolatedDatabaseAsync();
        using var factory = new AutoCastWebApplicationFactory(database.ConnectionString);

        var (productionId, ownerUserId) = await SeedProductionAsync(factory);
        var (executionId, stepId, message) = await StartWorkflowStepAsync(
            factory, productionId, "generate-thumbnail", DomainTestData.At(10));

        const string stepKey = "generate-thumbnail";
        var stageEffect = new ScriptedWorkflowStageEffect();
        stageEffect.Script(stepKey, (invocationNumber, _) => invocationNumber == 1
            ? ProviderOutcome<WorkflowStageEffectResult>.Failed(ProviderFailure.Create(
                ProviderFailureCategory.Transient,
                "fake-provider",
                "The provider timed out.",
                Guid.NewGuid(),
                DomainTestData.At(11)))
            : ProviderOutcome<WorkflowStageEffectResult>.Success(new WorkflowStageEffectResult(null)));

        // The automatic retry is scheduled but deliberately never fired here, modeling a stuck or
        // slow background worker: the retryable failure just sits there until a human intervenes.
        var retryScheduler = new FakeWorkflowRetryScheduler();
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var executor = CreateExecutor(scope, stageEffect, retryScheduler: retryScheduler);
            await executor.ExecuteAsync(message, CancellationToken.None);
        }

        Assert.Single(retryScheduler.ScheduledRetries);

        await using var verifyFailedScope = factory.Services.CreateAsyncScope();
        var failedRepository = verifyFailedScope.ServiceProvider.GetRequiredService<IWorkflowExecutionRepository>();
        var failedProduction = await failedRepository.FindByProductionIdAsync(productionId, CancellationToken.None);
        Assert.NotNull(failedProduction);
        Assert.Equal(ProductionState.Failed, failedProduction.State);
        Assert.True(failedProduction.Retryable);

        // An operator, via TASK-WF-07's retry command, manually unsticks the production rather
        // than waiting for the (never-fired) scheduled Hangfire retry.
        var retryDispatcher = new FakeWorkflowStepDispatcher();
        WorkflowStep retriedStep;
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var retryCommand = new WorkflowStepRetryCommand(
                scope.ServiceProvider.GetRequiredService<IWorkflowExecutionRepository>(),
                scope.ServiceProvider.GetRequiredService<IChannelRepository>(),
                retryDispatcher,
                TimeProvider.System,
                NullLogger<WorkflowStepRetryCommand>.Instance);
            retriedStep = await retryCommand.ExecuteAsync(
                productionId, executionId, stepId, ownerUserId, CancellationToken.None);
        }

        Assert.Equal(WorkflowStepStatus.Running, retriedStep.Status);
        Assert.Equal(2, retriedStep.AttemptNumber);
        var redispatched = Assert.Single(retryDispatcher.Dispatched);

        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var executor = CreateExecutor(scope, stageEffect);
            await executor.ExecuteAsync(redispatched, CancellationToken.None);
        }

        // The scheduled-but-never-fired retry was bypassed entirely by the manual recovery path -
        // it is still the only entry ever recorded, proving the operator's retry (not the
        // scheduler) drove the step to completion.
        Assert.Single(retryScheduler.ScheduledRetries);

        await using var verifyScope = factory.Services.CreateAsyncScope();
        var repository = verifyScope.ServiceProvider.GetRequiredService<IWorkflowExecutionRepository>();
        var production = await repository.FindByProductionIdAsync(productionId, CancellationToken.None);
        Assert.NotNull(production);
        var execution = production.GetWorkflow(executionId);
        Assert.Equal(WorkflowExecutionStatus.Completed, execution.Status);
        var finalStep = execution.Steps.Where(s => s.Key == stepKey).OrderByDescending(s => s.AttemptNumber).First();
        Assert.Equal(WorkflowStepStatus.Succeeded, finalStep.Status);
        Assert.Equal(2, finalStep.AttemptNumber);
    }

    private static WorkflowStepExecutor CreateExecutor(
        AsyncServiceScope scope,
        IWorkflowStageEffect stageEffect,
        WorkflowRetryPolicy? retryPolicy = null,
        IWorkflowRetryScheduler? retryScheduler = null) =>
        new(
            scope.ServiceProvider.GetRequiredService<IWorkflowExecutionRepository>(),
            stageEffect,
            retryPolicy ?? new WorkflowRetryPolicy(),
            retryScheduler ?? new FakeWorkflowRetryScheduler(),
            // Resolved from the real composition root (a singleton) rather than defaulted to a
            // fresh instance, so cancellation scenarios can signal the very same registry instance
            // the executor observes.
            scope.ServiceProvider.GetRequiredService<IWorkflowExecutionCancellationRegistry>(),
            TimeProvider.System,
            NullLogger<WorkflowStepExecutor>.Instance);

    private static ApprovalGateService CreateApprovalGateService(AsyncServiceScope scope, IWorkflowStepDispatcher dispatcher) =>
        new(
            scope.ServiceProvider.GetRequiredService<IWorkflowExecutionRepository>(),
            scope.ServiceProvider.GetRequiredService<IChannelRepository>(),
            dispatcher,
            TimeProvider.System,
            NullLogger<ApprovalGateService>.Instance);

    /// <summary>
    /// Builds an <see cref="IServiceScopeFactory"/> resolving the given executor, mirroring the
    /// per-message-scope resolution the real <see cref="InProcessWorkflowStepDispatchProcessor"/>
    /// performs against a scoped <see cref="IWorkflowStepExecutor"/> registration.
    /// </summary>
    private static IServiceScopeFactory CreateScopeFactory(IWorkflowStepExecutor executor)
    {
        var services = new ServiceCollection();
        services.AddSingleton(executor);
        return services.BuildServiceProvider().GetRequiredService<IServiceScopeFactory>();
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(5);
        while (!condition())
        {
            if (DateTime.UtcNow > deadline)
            {
                throw new TimeoutException("Timed out waiting for the expected condition.");
            }

            await Task.Delay(10);
        }
    }

    private static async Task<(Guid ProductionId, string OwnerUserId)> SeedProductionAsync(AutoCastWebApplicationFactory factory)
    {
        Guid productionId;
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

            context.Channels.Add(channel);
            await context.SaveChangesAsync();

            productionId = production.Id;
            ownerUserId = user.Id;
        }

        return (productionId, ownerUserId);
    }

    private static async Task<(Guid ExecutionId, Guid StepId, WorkflowStepDispatchMessage Message)> StartWorkflowStepAsync(
        AutoCastWebApplicationFactory factory,
        Guid productionId,
        string stepKey,
        DateTimeOffset startedAtUtc)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var repository = scope.ServiceProvider.GetRequiredService<IWorkflowExecutionRepository>();
        var production = await repository.FindByProductionIdAsync(productionId, CancellationToken.None);
        Assert.NotNull(production);

        // A prior stage's completion (via the real WorkflowStepExecutor) touches the production
        // using TimeProvider.System, which can already be later than a fixed
        // DomainTestData-anchored timestamp. Clamp forward to the production's own clock so this
        // helper never violates the "no earlier than UpdatedAtUtc" invariant when chaining
        // several sequential WorkflowExecutions against the same production.
        var effectiveTimestamp = startedAtUtc > production.UpdatedAtUtc ? startedAtUtc : production.UpdatedAtUtc;

        var execution = production.StartWorkflow(effectiveTimestamp);
        var step = production.StartWorkflowStep(execution.Id, stepKey, effectiveTimestamp, inputAssetId: null);
        await repository.SaveChangesAsync(CancellationToken.None);

        var message = WorkflowStepDispatchMessage.Create(
            productionId, execution.Id, step.Id, stepKey, attemptNumber: 1, inputAssetId: null, effectiveTimestamp);

        return (execution.Id, step.Id, message);
    }
}
