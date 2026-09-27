using AutoCast.Application.Workflow.Diagnostics;
using AutoCast.Domain.Channels;
using AutoCast.Domain.Enums;
using AutoCast.Domain.Productions;
using AutoCast.Tests.Domain;
using AutoCast.Tests.Support.Fakes;

namespace AutoCast.Tests.Application;

/// <summary>
/// Pure unit tests (no database, no Docker) for <see cref="ProductionHealthDetector"/> (TASK-OBS-05;
/// GitHub issue #138), covering each detected condition's threshold boundary: a step/slot just under
/// vs. just over its configured age, and a retry-exhausted vs. not-yet-exhausted failure.
/// </summary>
public sealed class ProductionHealthDetectorTests
{
    private static readonly ProductionHealthMonitorOptions Options = new()
    {
        StuckRunningStepThreshold = TimeSpan.FromMinutes(30),
        StuckWaitingForApprovalThreshold = TimeSpan.FromHours(24),
        MissedCadenceGrace = TimeSpan.FromHours(1),
        QueueBacklogThreshold = 50,
        ReArmInterval = TimeSpan.FromHours(1)
    };

    [Fact]
    public async Task DetectAsync_flags_a_running_step_past_the_stuck_threshold()
    {
        var now = DomainTestData.At(0);
        var (channel, production, execution, step) = SeedRunningStep(startedAtUtc: now - TimeSpan.FromMinutes(40));

        var signals = await Detect(channel, [production], now);

        var signal = Assert.Single(signals, s => s.Kind == ProductionHealthSignalKind.StuckRunningStep);
        Assert.Equal(channel.Id, signal.ChannelId);
        Assert.Equal(production.Id, signal.ProductionId);
        Assert.Equal(execution.Id, signal.WorkflowExecutionId);
        Assert.Equal(step.Id, signal.WorkflowStepId);
        Assert.Equal(step.Key, signal.WorkflowStepKey);
        Assert.Contains(production.Id.ToString(), signal.Message, StringComparison.Ordinal);
        Assert.Contains(step.Id.ToString(), signal.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task DetectAsync_does_not_flag_a_running_step_just_under_the_stuck_threshold()
    {
        var now = DomainTestData.At(0);
        var (channel, production, _, _) = SeedRunningStep(startedAtUtc: now - TimeSpan.FromMinutes(20));

        var signals = await Detect(channel, [production], now);

        Assert.DoesNotContain(signals, s => s.Kind == ProductionHealthSignalKind.StuckRunningStep);
    }

    [Fact]
    public async Task DetectAsync_does_not_flag_a_step_that_already_completed_even_after_a_long_time()
    {
        var now = DomainTestData.At(0);
        var startedAt = now - TimeSpan.FromHours(2);
        var channel = CreateChannelFarInThePast();
        var idea = AddIdea(channel, startedAt);
        var production = channel.AcceptIdeaAndCreateProduction(idea.Id, startedAt);
        var execution = production.StartWorkflow(startedAt);
        var step = production.StartWorkflowStep(execution.Id, "generate-script", startedAt, null);
        production.CompleteWorkflowStep(execution.Id, step.Id, null, startedAt + TimeSpan.FromMinutes(1));

        var signals = await Detect(channel, [production], now);

        Assert.Empty(signals);
    }

    [Fact]
    public async Task DetectAsync_flags_a_waiting_for_approval_step_past_its_threshold()
    {
        var now = DomainTestData.At(0);
        var waitingSince = now - TimeSpan.FromHours(25);
        var (channel, production, execution, step) = SeedWaitingForApprovalStep(waitingAtUtc: waitingSince);

        var signals = await Detect(channel, [production], now);

        var signal = Assert.Single(signals, s => s.Kind == ProductionHealthSignalKind.StuckWaitingForApprovalStep);
        Assert.Equal(step.Id, signal.WorkflowStepId);
        Assert.Equal(execution.Id, signal.WorkflowExecutionId);
    }

    [Fact]
    public async Task DetectAsync_does_not_flag_a_waiting_for_approval_step_just_under_its_threshold()
    {
        var now = DomainTestData.At(0);
        var waitingSince = now - TimeSpan.FromHours(20);
        var (channel, production, _, _) = SeedWaitingForApprovalStep(waitingAtUtc: waitingSince);

        var signals = await Detect(channel, [production], now);

        Assert.DoesNotContain(signals, s => s.Kind == ProductionHealthSignalKind.StuckWaitingForApprovalStep);
    }

    [Fact]
    public async Task DetectAsync_flags_a_production_whose_failure_has_exhausted_its_retry_budget()
    {
        var now = DomainTestData.At(0);
        var (channel, production, step) = SeedFailedProduction(retryable: false, failedAtUtc: now - TimeSpan.FromMinutes(5));

        var signals = await Detect(channel, [production], now);

        var signal = Assert.Single(signals, s => s.Kind == ProductionHealthSignalKind.RetryBudgetExhausted);
        Assert.Equal(production.Id, signal.ProductionId);
        Assert.Equal(step.Id, signal.WorkflowStepId);
        Assert.Contains("Invalid source response.", signal.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task DetectAsync_does_not_flag_a_production_whose_failure_is_still_retryable()
    {
        var now = DomainTestData.At(0);
        var (channel, production, _) = SeedFailedProduction(retryable: true, failedAtUtc: now - TimeSpan.FromMinutes(5));

        var signals = await Detect(channel, [production], now);

        Assert.DoesNotContain(signals, s => s.Kind == ProductionHealthSignalKind.RetryBudgetExhausted);
    }

    [Fact]
    public async Task DetectAsync_flags_a_calendar_slot_scheduled_time_that_has_passed_beyond_the_grace_period()
    {
        var now = DomainTestData.At(0);
        var channel = CreateChannelFarInThePast();
        var slot = channel.AddCalendarSlot(scheduledAtUtc: now - TimeSpan.FromHours(2), createdAtUtc: now - TimeSpan.FromDays(1));

        var signals = await Detect(channel, [], now);

        var signal = Assert.Single(signals, s => s.Kind == ProductionHealthSignalKind.MissedPublishingCadence);
        Assert.Equal(slot.Id, signal.CalendarSlotId);
        Assert.Equal(channel.Id, signal.ChannelId);
    }

    [Fact]
    public async Task DetectAsync_does_not_flag_a_calendar_slot_still_on_time()
    {
        var now = DomainTestData.At(0);
        var channel = CreateChannelFarInThePast();
        channel.AddCalendarSlot(scheduledAtUtc: now + TimeSpan.FromHours(3), createdAtUtc: now - TimeSpan.FromDays(1));

        var signals = await Detect(channel, [], now);

        Assert.DoesNotContain(signals, s => s.Kind == ProductionHealthSignalKind.MissedPublishingCadence);
    }

    [Fact]
    public async Task DetectAsync_does_not_flag_a_completed_or_cancelled_calendar_slot()
    {
        var now = DomainTestData.At(0);
        var channel = CreateChannelFarInThePast();
        var slot = channel.AddCalendarSlot(scheduledAtUtc: now - TimeSpan.FromHours(2), createdAtUtc: now - TimeSpan.FromDays(1));
        channel.CompleteCalendarSlot(slot.Id, now);

        var signals = await Detect(channel, [], now);

        Assert.Empty(signals);
    }

    [Fact]
    public async Task DetectAsync_flags_backlog_growth_above_the_configured_threshold()
    {
        var now = DomainTestData.At(0);
        var channel = DomainTestData.CreateChannel();

        var signals = await Detect(channel, [], now, pendingBacklogCount: 51);

        var signal = Assert.Single(signals, s => s.Kind == ProductionHealthSignalKind.QueueBacklogGrowth);
        Assert.Contains("51", signal.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task DetectAsync_does_not_flag_backlog_at_or_below_the_configured_threshold()
    {
        var now = DomainTestData.At(0);
        var channel = DomainTestData.CreateChannel();

        var signals = await Detect(channel, [], now, pendingBacklogCount: 50);

        Assert.DoesNotContain(signals, s => s.Kind == ProductionHealthSignalKind.QueueBacklogGrowth);
    }

    [Fact]
    public async Task DetectAsync_returns_no_signals_when_nothing_is_wrong()
    {
        var now = DomainTestData.At(0);
        var channel = DomainTestData.CreateChannel();

        var signals = await Detect(channel, [], now);

        Assert.Empty(signals);
    }

    private static async Task<IReadOnlyList<ProductionHealthSignal>> Detect(
        Channel channel, IReadOnlyList<Production> productions, DateTimeOffset nowUtc, int pendingBacklogCount = 0)
    {
        var channelRepository = new InMemoryChannelRepository();
        channelRepository.Seed(channel);
        var workflowRepository = new InMemoryMultiProductionWorkflowExecutionRepository(productions);
        var backlogProbe = new FakeWorkflowBacklogProbe(pendingBacklogCount);
        var detector = new ProductionHealthDetector(channelRepository, workflowRepository, backlogProbe, Options);

        return await detector.DetectAsync(nowUtc, CancellationToken.None);
    }

    /// <summary>
    /// Creates a channel with a creation timestamp far enough in the past that every timestamp used
    /// by these tests - including a "now minus several hours/days" one for a stuck step or missed
    /// calendar slot - is still chronologically after the channel's own creation, satisfying
    /// <c>Channel</c>'s monotonic-timestamp invariant.
    /// </summary>
    private static Channel CreateChannelFarInThePast() =>
        DomainTestData.CreateChannel(createdAtUtc: DomainTestData.At(0) - TimeSpan.FromDays(60));

    private static ContentIdea AddIdea(Channel channel, DateTimeOffset atUtc) =>
        channel.AddIdea(
            "Test topic", "Test angle", "Test rationale", "Test audience", 600,
            ContentIdeaProvenance.Manual("test"), atUtc);

    private static (Channel Channel, Production Production, WorkflowExecution Execution, WorkflowStep Step) SeedRunningStep(
        DateTimeOffset startedAtUtc)
    {
        var channel = CreateChannelFarInThePast();
        var idea = AddIdea(channel, startedAtUtc - TimeSpan.FromMinutes(1));
        var production = channel.AcceptIdeaAndCreateProduction(idea.Id, startedAtUtc - TimeSpan.FromMinutes(1));
        var execution = production.StartWorkflow(startedAtUtc - TimeSpan.FromMinutes(1));
        var step = production.StartWorkflowStep(execution.Id, "generate-script", startedAtUtc, null);
        return (channel, production, execution, step);
    }

    private static (Channel Channel, Production Production, WorkflowExecution Execution, WorkflowStep Step) SeedWaitingForApprovalStep(
        DateTimeOffset waitingAtUtc)
    {
        var setupAtUtc = waitingAtUtc - TimeSpan.FromMinutes(5);
        var channel = CreateChannelFarInThePast();
        var idea = AddIdea(channel, setupAtUtc);
        var production = channel.AcceptIdeaAndCreateProduction(idea.Id, setupAtUtc);
        var execution = production.StartWorkflow(setupAtUtc);
        var step = production.StartWorkflowStep(execution.Id, "review-topic", setupAtUtc, null);
        var approval = production.RequestApproval(ApprovalGate.Topic, 1, "reviewer", setupAtUtc);
        production.WaitWorkflowStepForApproval(execution.Id, step.Id, approval.Id, waitingAtUtc);
        return (channel, production, execution, step);
    }

    private static (Channel Channel, Production Production, WorkflowStep Step) SeedFailedProduction(
        bool retryable, DateTimeOffset failedAtUtc)
    {
        var setupAtUtc = failedAtUtc - TimeSpan.FromMinutes(5);
        var channel = CreateChannelFarInThePast();
        var idea = AddIdea(channel, setupAtUtc);
        var production = channel.AcceptIdeaAndCreateProduction(idea.Id, setupAtUtc);
        var execution = production.StartWorkflow(setupAtUtc);
        var step = production.StartWorkflowStep(execution.Id, "research-topic", setupAtUtc, null);
        production.FailWorkflowStep(execution.Id, step.Id, "Invalid source response.", retryable, failedAtUtc);
        return (channel, production, step);
    }
}
