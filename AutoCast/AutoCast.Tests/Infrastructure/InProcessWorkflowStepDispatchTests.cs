using System.Collections.Concurrent;
using System.Diagnostics;
using AutoCast.Application.Workflow;
using AutoCast.Application.Workflow.Diagnostics;
using AutoCast.Infrastructure.Workflow;
using AutoCast.Tests.Application;
using AutoCast.Tests.Support.Fakes;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace AutoCast.Tests.Infrastructure;

/// <summary>
/// Exercises <see cref="InProcessWorkflowStepDispatchQueue"/>,
/// <see cref="InProcessWorkflowStepDispatcher"/>, and <see cref="InProcessWorkflowStepDispatchProcessor"/>
/// together as the safe local fallback for the Service Bus dispatch contract described in EPIC-WF
/// (TASK-WF-02): duplicate suppression, bounded redelivery with eventual dead-lettering, immediate
/// dead-lettering of permanent failures, and resuming a pending delivery after a simulated worker
/// crash. Purely in-memory: no Docker/Testcontainers dependency.
/// </summary>
public sealed class InProcessWorkflowStepDispatchTests
{
    private static readonly Guid ProductionId = Guid.NewGuid();
    private static readonly Guid WorkflowExecutionId = Guid.NewGuid();
    private static readonly DateTimeOffset DispatchedAtUtc = DateTimeOffset.UtcNow;

    [Fact]
    public async Task Duplicate_dispatch_of_the_same_attempt_is_delivered_only_once()
    {
        var queue = new InProcessWorkflowStepDispatchQueue();
        var dispatcher = new InProcessWorkflowStepDispatcher(queue, NullLogger<InProcessWorkflowStepDispatcher>.Instance);
        var executor = new FakeWorkflowStepExecutor();
        using var processor = new InProcessWorkflowStepDispatchProcessor(
            queue, CreateScopeFactory(executor), NullLogger<InProcessWorkflowStepDispatchProcessor>.Instance);

        var message = CreateMessage(attemptNumber: 1);
        await dispatcher.DispatchAsync(message, CancellationToken.None);
        await dispatcher.DispatchAsync(message, CancellationToken.None);

        await processor.StartAsync(CancellationToken.None);
        await WaitUntilAsync(() => executor.Invocations.Count >= 1);
        await Task.Delay(50); // Give a duplicate delivery, if any, a chance to arrive.
        await processor.StopAsync(CancellationToken.None);

        var invocation = Assert.Single(executor.Invocations);
        Assert.Equal(message.IdempotencyKey, invocation.IdempotencyKey);
    }

    [Fact]
    public async Task A_message_that_keeps_failing_transiently_is_dead_lettered_after_the_bound_is_exceeded()
    {
        const int maxDeliveryCount = 3;
        var queue = new InProcessWorkflowStepDispatchQueue(maxDeliveryCount);
        var dispatcher = new InProcessWorkflowStepDispatcher(queue, NullLogger<InProcessWorkflowStepDispatcher>.Instance);
        var executor = new FakeWorkflowStepExecutor { Behavior = FakeWorkflowStepExecutorBehaviorMode.ThrowTransient };
        using var processor = new InProcessWorkflowStepDispatchProcessor(
            queue, CreateScopeFactory(executor), NullLogger<InProcessWorkflowStepDispatchProcessor>.Instance);

        var message = CreateMessage(attemptNumber: 1);
        await dispatcher.DispatchAsync(message, CancellationToken.None);

        await processor.StartAsync(CancellationToken.None);
        await WaitUntilAsync(() => queue.DeadLetteredMessages.Count >= 1);
        await processor.StopAsync(CancellationToken.None);

        Assert.Equal(maxDeliveryCount, executor.Invocations.Count);
        var deadLettered = Assert.Single(queue.DeadLetteredMessages);
        Assert.Equal(message.IdempotencyKey, deadLettered.IdempotencyKey);
    }

    [Fact]
    public async Task A_permanent_failure_is_dead_lettered_immediately_without_redelivery()
    {
        var queue = new InProcessWorkflowStepDispatchQueue(maxDeliveryCount: 5);
        var dispatcher = new InProcessWorkflowStepDispatcher(queue, NullLogger<InProcessWorkflowStepDispatcher>.Instance);
        var executor = new FakeWorkflowStepExecutor { Behavior = FakeWorkflowStepExecutorBehaviorMode.ThrowPermanent };
        using var processor = new InProcessWorkflowStepDispatchProcessor(
            queue, CreateScopeFactory(executor), NullLogger<InProcessWorkflowStepDispatchProcessor>.Instance);

        var message = CreateMessage(attemptNumber: 1);
        await dispatcher.DispatchAsync(message, CancellationToken.None);

        await processor.StartAsync(CancellationToken.None);
        await WaitUntilAsync(() => queue.DeadLetteredMessages.Count >= 1);
        await processor.StopAsync(CancellationToken.None);

        Assert.Single(executor.Invocations);
        Assert.Single(queue.DeadLetteredMessages);
    }

    [Fact]
    public async Task Recreating_the_processor_after_a_simulated_restart_resumes_pending_work()
    {
        var queue = new InProcessWorkflowStepDispatchQueue();
        var dispatcher = new InProcessWorkflowStepDispatcher(queue, NullLogger<InProcessWorkflowStepDispatcher>.Instance);

        // The first ("pre-crash") processor successfully drains one message, then is stopped -
        // modeling an orderly-enough shutdown of the worker that owned it.
        var earlierMessage = CreateMessage(attemptNumber: 1);
        await dispatcher.DispatchAsync(earlierMessage, CancellationToken.None);

        var firstExecutor = new FakeWorkflowStepExecutor();
        using (var firstProcessor = new InProcessWorkflowStepDispatchProcessor(
            queue, CreateScopeFactory(firstExecutor), NullLogger<InProcessWorkflowStepDispatchProcessor>.Instance))
        {
            await firstProcessor.StartAsync(CancellationToken.None);
            await WaitUntilAsync(() => firstExecutor.Invocations.Count >= 1);
            await firstProcessor.StopAsync(CancellationToken.None);
        }

        Assert.Single(firstExecutor.Invocations);

        // A second message is dispatched while no processor is attached to the queue at all -
        // modeling work that arrives after the crash but before its replacement worker starts.
        var pendingMessage = CreateMessage(attemptNumber: 1, stepKey: "generate-voiceover");
        await dispatcher.DispatchAsync(pendingMessage, CancellationToken.None);

        // Recovery: a brand-new processor instance against the same underlying queue picks the
        // pending message up and completes it, proving the queue's state - not any particular
        // processor instance's in-memory state - is what survives the simulated crash.
        var secondExecutor = new FakeWorkflowStepExecutor();
        using var secondProcessor = new InProcessWorkflowStepDispatchProcessor(
            queue, CreateScopeFactory(secondExecutor), NullLogger<InProcessWorkflowStepDispatchProcessor>.Instance);
        await secondProcessor.StartAsync(CancellationToken.None);
        await WaitUntilAsync(() => secondExecutor.Invocations.Count >= 1);
        await secondProcessor.StopAsync(CancellationToken.None);

        var invocation = Assert.Single(secondExecutor.Invocations);
        Assert.Equal(pendingMessage.IdempotencyKey, invocation.IdempotencyKey);
        Assert.Empty(queue.DeadLetteredMessages);
    }

    [Fact]
    public async Task Dispatching_under_an_ambient_activity_lets_the_processor_resume_the_same_trace()
    {
        using var listener = WorkflowTelemetryTests.ListenToWorkflowActivitySource();
        var startedActivities = new ConcurrentQueue<Activity>();
        listener.ActivityStarted = startedActivities.Enqueue;

        var queue = new InProcessWorkflowStepDispatchQueue();
        var dispatcher = new InProcessWorkflowStepDispatcher(queue, NullLogger<InProcessWorkflowStepDispatcher>.Instance);
        var executor = new FakeWorkflowStepExecutor();
        using var processor = new InProcessWorkflowStepDispatchProcessor(
            queue, CreateScopeFactory(executor), NullLogger<InProcessWorkflowStepDispatchProcessor>.Instance);

        // The Dispatch activity started inside InProcessWorkflowStepDispatcher.DispatchAsync is a
        // child of this ambient activity (simulating the approval-gate/retry caller's own activity),
        // and its trace context is what the queue captures and the processor later resumes.
        using var callerActivity = WorkflowTelemetry.ActivitySource.StartActivity("test.caller");

        var message = CreateMessage(attemptNumber: 1);
        await dispatcher.DispatchAsync(message, CancellationToken.None);

        await processor.StartAsync(CancellationToken.None);
        await WaitUntilAsync(() => executor.Invocations.Count >= 1);
        await processor.StopAsync(CancellationToken.None);

        // Filtered by this class's own (Guid.NewGuid()-unique) ProductionId, not just OperationName:
        // this test assembly runs multiple test collections in parallel, several of which start
        // activities of the same name against the same process-wide ActivitySource.
        var dispatchActivity = Assert.Single(
            startedActivities,
            activity => activity.OperationName == WorkflowTelemetry.ActivityNames.Dispatch &&
                        Equals(activity.GetTagItem(WorkflowTelemetry.Tags.ProductionId), ProductionId));
        var consumeActivity = Assert.Single(
            startedActivities,
            activity => activity.OperationName == WorkflowTelemetry.ActivityNames.Consume &&
                        Equals(activity.GetTagItem(WorkflowTelemetry.Tags.ProductionId), ProductionId));

        Assert.Equal(dispatchActivity.TraceId, consumeActivity.TraceId);
        Assert.Equal(dispatchActivity.SpanId, consumeActivity.ParentSpanId);
        if (callerActivity is not null)
        {
            Assert.Equal(callerActivity.TraceId, dispatchActivity.TraceId);
        }
    }

    private static WorkflowStepDispatchMessage CreateMessage(int attemptNumber, string stepKey = "generate-script") =>
        WorkflowStepDispatchMessage.Create(
            ProductionId, WorkflowExecutionId, Guid.NewGuid(), stepKey, attemptNumber,
            inputAssetId: null, DispatchedAtUtc);

    /// <summary>
    /// Builds an <see cref="IServiceScopeFactory"/> resolving the given fake executor, mirroring
    /// the per-message-scope resolution the real processor performs against a scoped
    /// <c>IWorkflowStepExecutor</c> registration.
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
}
