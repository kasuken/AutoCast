using System.Collections.Concurrent;
using System.Diagnostics.Metrics;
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
using Microsoft.Extensions.Time.Testing;

namespace AutoCast.Tests.Application;

/// <summary>
/// Unit tests (no database, no Docker) proving that <see cref="WorkflowStepExecutor"/> and
/// <see cref="WorkflowRetryProcessor"/>/<see cref="WorkflowStepRetryCommand"/> record the
/// queue-delay, step-duration, and attempt/retry-rate metrics added for TASK-OBS-03 (GitHub issue
/// #139), with bounded-cardinality tags (a fixed stage key and a fixed outcome enum value - never a
/// raw <see cref="Guid"/> or other unbounded value).
/// </summary>
/// <remarks>
/// Each test uses its own unique stage key (rather than sharing a fixed one like
/// <c>"generate-thumbnail"</c>) so its <see cref="MeterListener"/> - which necessarily observes the
/// whole process-wide <see cref="WorkflowTelemetry.Meter"/>, since these metrics deliberately carry
/// no per-attempt correlation id to filter by - cannot be confused by another test's concurrently
/// recorded measurement of the same stage/outcome (this assembly runs test collections in parallel).
/// </remarks>
public sealed class WorkflowMetricsTests
{
    [Fact]
    public async Task ExecuteAsync_records_step_duration_and_attempt_for_a_succeeded_attempt()
    {
        var stepKey = UniqueStepKey();
        using var listener = ListenToWorkflowMeter();
        var measurements = new ConcurrentQueue<RecordedMeasurement>();
        listener.SetMeasurementEventCallback<double>((instrument, value, tags, _) =>
            measurements.Enqueue(new RecordedMeasurement(instrument.Name, value, tags.ToArray())));
        listener.SetMeasurementEventCallback<long>((instrument, value, tags, _) =>
            measurements.Enqueue(new RecordedMeasurement(instrument.Name, value, tags.ToArray())));
        listener.Start();

        var (production, _, _, message) = SeedRunningStep(stepKey);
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
        listener.Dispose();

        var duration = Assert.Single(measurements, m => ForStep(m, "autocast.workflow.step.duration", stepKey));
        AssertBoundedTags(duration.Tags, stepKey, WorkflowTelemetry.Outcomes.Succeeded);
        Assert.True((double)duration.Value >= 0);

        var attempt = Assert.Single(measurements, m => ForStep(m, "autocast.workflow.step.attempts", stepKey));
        AssertBoundedTags(attempt.Tags, stepKey, WorkflowTelemetry.Outcomes.Succeeded);
        Assert.Equal(1L, (long)attempt.Value);

        var queueDelay = Assert.Single(measurements, m => ForStep(m, "autocast.workflow.step.queue_delay", stepKey));
        Assert.Equal(stepKey, Assert.Single(queueDelay.Tags, t => t.Key == WorkflowTelemetry.Tags.WorkflowStepKey).Value);
        Assert.True((double)queueDelay.Value >= 0);
    }

    [Fact]
    public async Task ExecuteAsync_records_a_failed_attempt_s_outcome()
    {
        var stepKey = UniqueStepKey();
        using var listener = ListenToWorkflowMeter();
        var measurements = new ConcurrentQueue<RecordedMeasurement>();
        listener.SetMeasurementEventCallback<double>((instrument, value, tags, _) =>
            measurements.Enqueue(new RecordedMeasurement(instrument.Name, value, tags.ToArray())));
        listener.SetMeasurementEventCallback<long>((instrument, value, tags, _) =>
            measurements.Enqueue(new RecordedMeasurement(instrument.Name, value, tags.ToArray())));
        listener.Start();

        var (production, _, _, message) = SeedRunningStep(stepKey);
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
        listener.Dispose();

        var duration = Assert.Single(measurements, m => ForStep(m, "autocast.workflow.step.duration", stepKey));
        AssertBoundedTags(duration.Tags, stepKey, WorkflowTelemetry.Outcomes.Failed);

        var attempt = Assert.Single(measurements, m => ForStep(m, "autocast.workflow.step.attempts", stepKey));
        AssertBoundedTags(attempt.Tags, stepKey, WorkflowTelemetry.Outcomes.Failed);
        Assert.Equal(1L, (long)attempt.Value);
    }

    [Fact]
    public async Task ExecuteAsync_records_the_queue_delay_between_dispatch_and_execution_start()
    {
        var stepKey = UniqueStepKey();
        var dispatchedAt = DomainTestData.At(4);
        var executionStartsAt = dispatchedAt.AddMilliseconds(250);
        var clock = new FakeTimeProvider(executionStartsAt);

        using var listener = ListenToWorkflowMeter();
        var measurements = new ConcurrentQueue<RecordedMeasurement>();
        listener.SetMeasurementEventCallback<double>((instrument, value, tags, _) =>
            measurements.Enqueue(new RecordedMeasurement(instrument.Name, value, tags.ToArray())));
        listener.Start();

        var (production, _, _, _) = SeedRunningStep(stepKey);
        var execution = production.WorkflowExecutions.Single();
        var step = execution.Steps.Single();
        var message = WorkflowStepDispatchMessage.Create(
            production.Id, execution.Id, step.Id, stepKey, attemptNumber: 1, inputAssetId: null, dispatchedAt);

        var repository = new InMemoryWorkflowExecutionRepository(production);
        var executor = new WorkflowStepExecutor(
            repository,
            new FakeWorkflowStageEffect
            {
                Outcome = ProviderOutcome<WorkflowStageEffectResult>.Success(new WorkflowStageEffectResult(null))
            },
            new WorkflowRetryPolicy(),
            new FakeWorkflowRetryScheduler(),
            new InProcessWorkflowExecutionCancellationRegistry(),
            clock,
            NullLogger<WorkflowStepExecutor>.Instance);

        await executor.ExecuteAsync(message, CancellationToken.None);
        listener.Dispose();

        var queueDelay = Assert.Single(measurements, m => ForStep(m, "autocast.workflow.step.queue_delay", stepKey));
        Assert.Equal(250d, (double)queueDelay.Value, precision: 3);
        Assert.Equal(stepKey, Assert.Single(queueDelay.Tags, t => t.Key == WorkflowTelemetry.Tags.WorkflowStepKey).Value);
    }

    [Fact]
    public async Task ProcessRetryAsync_increments_the_retry_counter_with_the_redispatched_outcome()
    {
        var stepKey = UniqueStepKey();
        using var listener = ListenToWorkflowMeter();
        var measurements = new ConcurrentQueue<RecordedMeasurement>();
        listener.SetMeasurementEventCallback<long>((instrument, value, tags, _) =>
            measurements.Enqueue(new RecordedMeasurement(instrument.Name, value, tags.ToArray())));
        listener.Start();

        var (production, executionId, stepId, _) = SeedRunningStep(stepKey);
        production.FailWorkflowStep(executionId, stepId, "The provider timed out.", retryable: true, DomainTestData.At(20));
        var repository = new InMemoryWorkflowExecutionRepository(production);
        var request = WorkflowRetryRequest.Create(production.Id, executionId, stepKey, null);
        var dispatcher = new FakeWorkflowStepDispatcher();

        var processor = new WorkflowRetryProcessor(
            repository, dispatcher, TimeProvider.System, NullLogger<WorkflowRetryProcessor>.Instance);

        await processor.ProcessRetryAsync(request);
        listener.Dispose();

        var retryAttempt = Assert.Single(measurements, m => ForStep(m, "autocast.workflow.step.retry_attempts", stepKey));
        AssertBoundedTags(retryAttempt.Tags, stepKey, WorkflowTelemetry.RetryOutcomes.Redispatched);
        Assert.Equal(1L, (long)retryAttempt.Value);
    }

    [Fact]
    public async Task ProcessRetryAsync_increments_the_retry_counter_with_the_not_retryable_outcome_for_a_non_failed_step()
    {
        var stepKey = UniqueStepKey();
        using var listener = ListenToWorkflowMeter();
        var measurements = new ConcurrentQueue<RecordedMeasurement>();
        listener.SetMeasurementEventCallback<long>((instrument, value, tags, _) =>
            measurements.Enqueue(new RecordedMeasurement(instrument.Name, value, tags.ToArray())));
        listener.Start();

        // The seeded step is still Running (never failed), so RetryFailedWorkflowStep must reject it.
        var (production, executionId, _, _) = SeedRunningStep(stepKey);
        var repository = new InMemoryWorkflowExecutionRepository(production);
        var request = WorkflowRetryRequest.Create(production.Id, executionId, stepKey, null);
        var dispatcher = new FakeWorkflowStepDispatcher();

        var processor = new WorkflowRetryProcessor(
            repository, dispatcher, TimeProvider.System, NullLogger<WorkflowRetryProcessor>.Instance);

        await processor.ProcessRetryAsync(request);
        listener.Dispose();

        var retryAttempt = Assert.Single(measurements, m => ForStep(m, "autocast.workflow.step.retry_attempts", stepKey));
        AssertBoundedTags(retryAttempt.Tags, stepKey, WorkflowTelemetry.RetryOutcomes.NotRetryable);
        Assert.Empty(dispatcher.Dispatched);
    }

    [Fact]
    public async Task RetryCommand_ExecuteAsync_increments_the_retry_counter_for_a_user_initiated_retry()
    {
        var stepKey = UniqueStepKey();
        using var listener = ListenToWorkflowMeter();
        var measurements = new ConcurrentQueue<RecordedMeasurement>();
        listener.SetMeasurementEventCallback<long>((instrument, value, tags, _) =>
            measurements.Enqueue(new RecordedMeasurement(instrument.Name, value, tags.ToArray())));
        listener.Start();

        var (channel, production, executionId, stepId, _) = SeedRunningStepWithChannel(stepKey);
        production.FailWorkflowStep(executionId, stepId, "The provider timed out.", retryable: true, DomainTestData.At(20));
        var repository = new InMemoryWorkflowExecutionRepository(production);
        var channelRepository = new InMemoryChannelRepository();
        channelRepository.Seed(channel);
        var dispatcher = new FakeWorkflowStepDispatcher();

        var command = new WorkflowStepRetryCommand(
            repository, channelRepository, dispatcher, TimeProvider.System, NullLogger<WorkflowStepRetryCommand>.Instance);

        await command.ExecuteAsync(production.Id, executionId, stepId, "test-user", CancellationToken.None);
        listener.Dispose();

        var retryAttempt = Assert.Single(measurements, m => ForStep(m, "autocast.workflow.step.retry_attempts", stepKey));
        AssertBoundedTags(retryAttempt.Tags, stepKey, WorkflowTelemetry.RetryOutcomes.Redispatched);
        Assert.Equal(1L, (long)retryAttempt.Value);
    }

    /// <summary>
    /// Matches a measurement by instrument name and its <c>WorkflowStepKey</c> tag - not just
    /// instrument name - because these metrics deliberately carry no per-attempt correlation id
    /// (that would defeat their bounded cardinality), so a listener observing the whole
    /// process-wide Meter must otherwise disambiguate this test's own measurement from another
    /// concurrently running test's.
    /// </summary>
    private static bool ForStep(RecordedMeasurement measurement, string instrumentName, string stepKey) =>
        measurement.InstrumentName == instrumentName &&
        measurement.Tags.Any(tag => tag.Key == WorkflowTelemetry.Tags.WorkflowStepKey && Equals(tag.Value, stepKey));

    private static void AssertBoundedTags(
        IReadOnlyCollection<KeyValuePair<string, object?>> tags, string expectedStepKey, string expectedOutcome)
    {
        // Bounded cardinality (TASK-OBS-03): exactly the stage key and outcome tags, both bounded,
        // fixed-set string values - never a raw Guid (ProductionId/WorkflowExecutionId/WorkflowStepId)
        // or other unbounded value.
        Assert.Equal(2, tags.Count);
        Assert.All(tags, tag => Assert.IsType<string>(tag.Value));
        Assert.Equal(expectedStepKey, Assert.Single(tags, t => t.Key == WorkflowTelemetry.Tags.WorkflowStepKey).Value);
        Assert.Equal(expectedOutcome, Assert.Single(tags, t => t.Key == WorkflowTelemetry.Tags.Outcome).Value);
    }

    private static MeterListener ListenToWorkflowMeter()
    {
        var listener = new MeterListener
        {
            InstrumentPublished = (instrument, subscribedListener) =>
            {
                if (instrument.Meter.Name == WorkflowTelemetry.MeterName)
                {
                    subscribedListener.EnableMeasurementEvents(instrument);
                }
            }
        };
        return listener;
    }

    private static string UniqueStepKey() => $"metrics-test-{Guid.NewGuid():N}";

    private static (Production Production, Guid ExecutionId, Guid StepId, WorkflowStepDispatchMessage Message) SeedRunningStep(
        string stepKey)
    {
        var (_, production, executionId, stepId, message) = SeedRunningStepWithChannel(stepKey);
        return (production, executionId, stepId, message);
    }

    private static (Channel Channel, Production Production, Guid ExecutionId, Guid StepId, WorkflowStepDispatchMessage Message)
        SeedRunningStepWithChannel(string stepKey)
    {
        var channel = DomainTestData.CreateChannel();
        var idea = channel.AddIdea(
            "Test topic", "Test angle", "Test rationale", "Test audience", 600,
            ContentIdeaProvenance.Manual("test"), DomainTestData.At(0));
        var production = channel.AcceptIdeaAndCreateProduction(idea.Id, DomainTestData.At(1));
        var execution = production.StartWorkflow(DomainTestData.At(2));
        var step = production.StartWorkflowStep(execution.Id, stepKey, DomainTestData.At(3), null);

        var message = WorkflowStepDispatchMessage.Create(
            production.Id, execution.Id, step.Id, stepKey, attemptNumber: 1,
            inputAssetId: null, DomainTestData.At(4));

        return (channel, production, execution.Id, step.Id, message);
    }

    private readonly record struct RecordedMeasurement(string InstrumentName, object Value, KeyValuePair<string, object?>[] Tags);
}
