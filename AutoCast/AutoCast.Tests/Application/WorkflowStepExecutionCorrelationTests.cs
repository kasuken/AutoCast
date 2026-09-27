using System.Collections.Concurrent;
using System.Diagnostics;
using AutoCast.Application.Workflow;
using AutoCast.Application.Workflow.Diagnostics;
using AutoCast.Domain.Channels;
using AutoCast.Domain.Enums;
using AutoCast.Domain.Productions;
using AutoCast.Infrastructure.Workflow;
using AutoCast.Providers.Common;
using AutoCast.Tests.Domain;
using AutoCast.Tests.Support.Fakes;
using Microsoft.Extensions.Logging.Abstractions;

namespace AutoCast.Tests.Application;

/// <summary>
/// Pure unit tests (no database, no Docker) proving that <see cref="WorkflowStepExecutor.ExecuteAsync"/>
/// and <see cref="WorkflowRetryProcessor.ProcessRetryAsync"/> - the two entry points that respectively
/// execute a step attempt and are directly invoked by Hangfire for a scheduled retry - each emit a
/// correlation <see cref="Activity"/> carrying the expected Production/WorkflowExecution/WorkflowStep/
/// attempt tags (TASK-OBS-02, GitHub issue #134).
/// </summary>
public sealed class WorkflowStepExecutionCorrelationTests
{
    [Fact]
    public async Task ExecuteAsync_emits_an_activity_tagged_with_the_attempt_s_correlation_identifiers()
    {
        using var listener = WorkflowTelemetryTests.ListenToWorkflowActivitySource();
        var startedActivities = new ConcurrentQueue<Activity>();
        listener.ActivityStarted = startedActivities.Enqueue;

        var (production, executionId, stepId, message) = SeedRunningStep();
        var repository = new InMemoryWorkflowExecutionRepository(production);
        var stageEffect = new FakeWorkflowStageEffect
        {
            Outcome = ProviderOutcome<WorkflowStageEffectResult>.Success(new WorkflowStageEffectResult(null))
        };

        var executor = new WorkflowStepExecutor(
            repository,
            stageEffect,
            new WorkflowRetryPolicy(),
            new FakeWorkflowRetryScheduler(),
            new InProcessWorkflowExecutionCancellationRegistry(),
            TimeProvider.System,
            NullLogger<WorkflowStepExecutor>.Instance);

        await executor.ExecuteAsync(message, CancellationToken.None);

        // Filtered by this test's own (Guid.NewGuid()-unique) ProductionId, not just OperationName:
        // this test assembly runs multiple test collections in parallel, several of which start
        // activities of the same name against the same process-wide ActivitySource.
        var executeActivity = Assert.Single(
            startedActivities,
            activity => activity.OperationName == WorkflowTelemetry.ActivityNames.Execute &&
                        Equals(activity.GetTagItem(WorkflowTelemetry.Tags.ProductionId), production.Id));
        Assert.Equal(production.Id, executeActivity.GetTagItem(WorkflowTelemetry.Tags.ProductionId));
        Assert.Equal(executionId, executeActivity.GetTagItem(WorkflowTelemetry.Tags.WorkflowExecutionId));
        Assert.Equal(stepId, executeActivity.GetTagItem(WorkflowTelemetry.Tags.WorkflowStepId));
        Assert.Equal("generate-thumbnail", executeActivity.GetTagItem(WorkflowTelemetry.Tags.WorkflowStepKey));
        Assert.Equal(1, executeActivity.GetTagItem(WorkflowTelemetry.Tags.AttemptNumber));
        Assert.Equal("succeeded", executeActivity.GetTagItem(WorkflowTelemetry.Tags.Outcome));
    }

    [Fact]
    public async Task ExecuteAsync_tags_a_failed_attempt_as_failed_and_records_the_should_retry_decision()
    {
        using var listener = WorkflowTelemetryTests.ListenToWorkflowActivitySource();
        var startedActivities = new ConcurrentQueue<Activity>();
        listener.ActivityStarted = startedActivities.Enqueue;

        var (production, _, _, message) = SeedRunningStep();
        var repository = new InMemoryWorkflowExecutionRepository(production);
        var failure = ProviderFailure.Create(
            ProviderFailureCategory.Transient, "fake-provider", "The provider timed out.", Guid.NewGuid(), DomainTestData.At(20));
        var stageEffect = new FakeWorkflowStageEffect { Outcome = ProviderOutcome<WorkflowStageEffectResult>.Failed(failure) };

        var executor = new WorkflowStepExecutor(
            repository,
            stageEffect,
            new WorkflowRetryPolicy(),
            new FakeWorkflowRetryScheduler(),
            new InProcessWorkflowExecutionCancellationRegistry(),
            TimeProvider.System,
            NullLogger<WorkflowStepExecutor>.Instance);

        await executor.ExecuteAsync(message, CancellationToken.None);

        var executeActivity = Assert.Single(
            startedActivities,
            activity => activity.OperationName == WorkflowTelemetry.ActivityNames.Execute &&
                        Equals(activity.GetTagItem(WorkflowTelemetry.Tags.ProductionId), production.Id));
        Assert.Equal("failed", executeActivity.GetTagItem(WorkflowTelemetry.Tags.Outcome));
        Assert.Equal(true, executeActivity.GetTagItem("autocast.workflow_step.should_retry"));
        Assert.Equal(ActivityStatusCode.Error, executeActivity.Status);
    }

    [Fact]
    public async Task ExecuteAsync_never_leaks_a_secret_shaped_failure_message_into_the_activity_status_or_persisted_reason()
    {
        // TASK-OBS-06 (GitHub issue #135): proves the redaction guarantee holds at the actual sinks
        // an operator/alert would read from, not just on ProviderFailure.Message in isolation - the
        // OpenTelemetry Activity's error status (set from failure.Message by
        // WorkflowStepExecutor.ExecuteAsync) and the WorkflowStep/Production failure reason it
        // persists from that very same string.
        const string fakeSecret = "sk-FAKE-not-a-real-secret-9f8e7d6c5b4a";
        using var listener = WorkflowTelemetryTests.ListenToWorkflowActivitySource();
        var startedActivities = new ConcurrentQueue<Activity>();
        listener.ActivityStarted = startedActivities.Enqueue;

        var (production, executionId, stepId, message) = SeedRunningStep();
        var repository = new InMemoryWorkflowExecutionRepository(production);
        // A message shaped exactly like an adapter that failed to redact an echoed credential would
        // produce; ProviderFailure.Create must strip it before this failure even exists.
        var failure = ProviderFailure.Create(
            ProviderFailureCategory.Validation,
            "fake-provider",
            $"Rejected the call: invalid api-key={fakeSecret} supplied.",
            Guid.NewGuid(),
            DomainTestData.At(20));
        var stageEffect = new FakeWorkflowStageEffect { Outcome = ProviderOutcome<WorkflowStageEffectResult>.Failed(failure) };

        var executor = new WorkflowStepExecutor(
            repository,
            stageEffect,
            new WorkflowRetryPolicy(),
            new FakeWorkflowRetryScheduler(),
            new InProcessWorkflowExecutionCancellationRegistry(),
            TimeProvider.System,
            NullLogger<WorkflowStepExecutor>.Instance);

        await executor.ExecuteAsync(message, CancellationToken.None);

        // The secret never survived into ProviderFailure.Message itself.
        Assert.DoesNotContain(fakeSecret, failure.Message, StringComparison.Ordinal);

        var executeActivity = Assert.Single(
            startedActivities,
            activity => activity.OperationName == WorkflowTelemetry.ActivityNames.Execute &&
                        Equals(activity.GetTagItem(WorkflowTelemetry.Tags.ProductionId), production.Id));
        Assert.Equal(ActivityStatusCode.Error, executeActivity.Status);
        // ...nor into the trace status description set from that same message...
        Assert.DoesNotContain(fakeSecret, executeActivity.StatusDescription, StringComparison.Ordinal);
        Assert.NotNull(executeActivity.StatusDescription);
        // ...nor every tag value recorded on the activity...
        Assert.All(
            executeActivity.TagObjects,
            tag => Assert.DoesNotContain(fakeSecret, tag.Value?.ToString() ?? string.Empty, StringComparison.Ordinal));
        // ...nor the WorkflowStep/Production failure reason this same call persisted.
        var step = production.WorkflowExecutions.Single(e => e.Id == executionId).Steps.Single(s => s.Id == stepId);
        Assert.NotNull(step.FailureReason);
        Assert.DoesNotContain(fakeSecret, step.FailureReason, StringComparison.Ordinal);
        Assert.DoesNotContain(fakeSecret, production.FailureReason ?? string.Empty, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ProcessRetryAsync_emits_an_activity_spanning_the_hangfire_invoked_retry()
    {
        using var listener = WorkflowTelemetryTests.ListenToWorkflowActivitySource();
        var startedActivities = new ConcurrentQueue<Activity>();
        listener.ActivityStarted = startedActivities.Enqueue;

        var (production, executionId, stepId, _) = SeedRunningStep();
        production.FailWorkflowStep(executionId, stepId, "The provider timed out.", retryable: true, DomainTestData.At(20));
        var repository = new InMemoryWorkflowExecutionRepository(production);
        var request = WorkflowRetryRequest.Create(production.Id, executionId, "generate-thumbnail", null);
        var dispatcher = new FakeWorkflowStepDispatcher();

        var processor = new WorkflowRetryProcessor(
            repository, dispatcher, TimeProvider.System, NullLogger<WorkflowRetryProcessor>.Instance);

        await processor.ProcessRetryAsync(request);

        var retryActivity = Assert.Single(
            startedActivities,
            activity => activity.OperationName == WorkflowTelemetry.ActivityNames.Retry &&
                        Equals(activity.GetTagItem(WorkflowTelemetry.Tags.ProductionId), production.Id));
        Assert.Equal(production.Id, retryActivity.GetTagItem(WorkflowTelemetry.Tags.ProductionId));
        Assert.Equal(executionId, retryActivity.GetTagItem(WorkflowTelemetry.Tags.WorkflowExecutionId));
        Assert.Equal("generate-thumbnail", retryActivity.GetTagItem(WorkflowTelemetry.Tags.WorkflowStepKey));
        Assert.Equal(2, retryActivity.GetTagItem(WorkflowTelemetry.Tags.AttemptNumber));
        Assert.Equal("redispatched", retryActivity.GetTagItem(WorkflowTelemetry.Tags.Outcome));

        var dispatched = Assert.Single(dispatcher.Dispatched);
        Assert.Equal(2, dispatched.AttemptNumber);
    }

    private static (Production Production, Guid ExecutionId, Guid StepId, WorkflowStepDispatchMessage Message) SeedRunningStep()
    {
        var channel = DomainTestData.CreateChannel();
        var idea = channel.AddIdea(
            "Test topic", "Test angle", "Test rationale", "Test audience", 600,
            ContentIdeaProvenance.Manual("test"), DomainTestData.At(0));
        var production = channel.AcceptIdeaAndCreateProduction(idea.Id, DomainTestData.At(1));
        var execution = production.StartWorkflow(DomainTestData.At(2));
        var step = production.StartWorkflowStep(execution.Id, "generate-thumbnail", DomainTestData.At(3), null);

        var message = WorkflowStepDispatchMessage.Create(
            production.Id, execution.Id, step.Id, "generate-thumbnail", attemptNumber: 1,
            inputAssetId: null, DomainTestData.At(4));

        return (production, execution.Id, step.Id, message);
    }
}
