using AutoCast.Application.Abstractions;
using AutoCast.Domain.Channels;
using AutoCast.Domain.Enums;
using AutoCast.Domain.Productions;

namespace AutoCast.Application.Workflow.Diagnostics;

/// <summary>
/// Default <see cref="IProductionHealthDetector"/> implementation (TASK-OBS-05; GitHub issue #138).
/// Reads the single configured channel's Productions/WorkflowExecutions/WorkflowSteps and its
/// ContentCalendar (AGENTS.md's MVP scope is one channel; this mirrors the same
/// <see cref="IChannelRepository.FindAnyAsync"/> pattern <c>ProviderReadinessHealthCheck</c> already
/// uses), plus the workflow-step dispatch backlog, and reports every condition past its configured
/// threshold. Detection is purely additive over independent checks: a Production can surface more
/// than one signal in a single cycle (e.g. a stuck step and a missed calendar slot at once).
/// </summary>
public sealed class ProductionHealthDetector(
    IChannelRepository channelRepository,
    IWorkflowExecutionRepository workflowExecutionRepository,
    IWorkflowBacklogProbe backlogProbe,
    ProductionHealthMonitorOptions options) : IProductionHealthDetector
{
    private readonly IChannelRepository _channelRepository =
        channelRepository ?? throw new ArgumentNullException(nameof(channelRepository));

    private readonly IWorkflowExecutionRepository _workflowExecutionRepository =
        workflowExecutionRepository ?? throw new ArgumentNullException(nameof(workflowExecutionRepository));

    private readonly IWorkflowBacklogProbe _backlogProbe =
        backlogProbe ?? throw new ArgumentNullException(nameof(backlogProbe));

    private readonly ProductionHealthMonitorOptions _options =
        options ?? throw new ArgumentNullException(nameof(options));

    /// <inheritdoc />
    public async Task<IReadOnlyList<ProductionHealthSignal>> DetectAsync(
        DateTimeOffset nowUtc, CancellationToken cancellationToken)
    {
        var signals = new List<ProductionHealthSignal>();

        var channel = await _channelRepository.FindAnyAsync(cancellationToken).ConfigureAwait(false);
        if (channel is not null)
        {
            foreach (var productionSummary in channel.Productions)
            {
                var production = await _workflowExecutionRepository
                    .FindByProductionIdAsync(productionSummary.Id, cancellationToken)
                    .ConfigureAwait(false);
                if (production is null)
                {
                    continue;
                }

                DetectStuckSteps(channel.Id, production, nowUtc, signals);
                DetectRetryBudgetExhausted(channel.Id, production, nowUtc, signals);
            }

            DetectMissedCadence(channel, nowUtc, signals);
        }

        DetectQueueBacklog(nowUtc, signals);

        return signals;
    }

    private void DetectStuckSteps(
        Guid channelId, Production production, DateTimeOffset nowUtc, List<ProductionHealthSignal> signals)
    {
        foreach (var execution in production.WorkflowExecutions)
        {
            foreach (var step in execution.Steps)
            {
                switch (step.Status)
                {
                    case WorkflowStepStatus.Running when step.StartedAtUtc is { } startedAtUtc:
                        var runningAge = nowUtc - startedAtUtc;
                        if (runningAge > _options.StuckRunningStepThreshold)
                        {
                            signals.Add(BuildStuckStepSignal(
                                ProductionHealthSignalKind.StuckRunningStep,
                                channelId, production, execution, step, runningAge, nowUtc));
                        }

                        break;

                    case WorkflowStepStatus.WaitingForApproval when step.CompletedAtUtc is { } waitingSinceUtc:
                        var waitingAge = nowUtc - waitingSinceUtc;
                        if (waitingAge > _options.StuckWaitingForApprovalThreshold)
                        {
                            signals.Add(BuildStuckStepSignal(
                                ProductionHealthSignalKind.StuckWaitingForApprovalStep,
                                channelId, production, execution, step, waitingAge, nowUtc));
                        }

                        break;
                }
            }
        }
    }

    private ProductionHealthSignal BuildStuckStepSignal(
        ProductionHealthSignalKind kind,
        Guid channelId,
        Production production,
        WorkflowExecution execution,
        WorkflowStep step,
        TimeSpan age,
        DateTimeOffset nowUtc)
    {
        var threshold = kind == ProductionHealthSignalKind.StuckRunningStep
            ? _options.StuckRunningStepThreshold
            : _options.StuckWaitingForApprovalThreshold;

        return new ProductionHealthSignal
        {
            Kind = kind,
            // Keyed on the step id alone: a retried attempt gets a brand-new WorkflowStep id, so a
            // genuine retry is automatically treated as a new condition rather than suppressed by
            // the emitter's re-arm interval (see IProductionHealthSignalEmitter's remarks).
            DedupeKey = $"{kind}:{step.Id}",
            ChannelId = channelId,
            ProductionId = production.Id,
            WorkflowExecutionId = execution.Id,
            WorkflowStepId = step.Id,
            WorkflowStepKey = step.Key,
            AttemptNumber = step.AttemptNumber,
            Message =
                $"Production {production.Id} workflow step '{step.Key}' (step {step.Id}, attempt {step.AttemptNumber}) " +
                $"has been {step.Status} for {age:g}, past the configured {threshold:g} threshold.",
            DetectedAtUtc = nowUtc
        };
    }

    private static void DetectRetryBudgetExhausted(
        Guid channelId, Production production, DateTimeOffset nowUtc, List<ProductionHealthSignal> signals)
    {
        if (production.State != ProductionState.Failed || production.Retryable)
        {
            // Retryable failures are still eligible for an automatic retry (already scheduled by
            // WorkflowRetryPolicy/WorkflowRetryScheduler) and are not yet an exhausted condition.
            return;
        }

        if (production.FailedWorkflowStepId is not { } failedStepId)
        {
            return;
        }

        var failedStep = production.WorkflowExecutions
            .SelectMany(execution => execution.Steps)
            .FirstOrDefault(step => step.Id == failedStepId);

        signals.Add(new ProductionHealthSignal
        {
            Kind = ProductionHealthSignalKind.RetryBudgetExhausted,
            DedupeKey = $"{ProductionHealthSignalKind.RetryBudgetExhausted}:{failedStepId}",
            ChannelId = channelId,
            ProductionId = production.Id,
            WorkflowStepId = failedStepId,
            WorkflowStepKey = failedStep?.Key,
            AttemptNumber = failedStep?.AttemptNumber,
            Message =
                $"Production {production.Id} failed at workflow step '{failedStep?.Key ?? "(unknown)"}' " +
                $"(step {failedStepId}) and will not retry automatically: {production.FailureReason}",
            DetectedAtUtc = nowUtc
        });
    }

    private void DetectMissedCadence(Channel channel, DateTimeOffset nowUtc, List<ProductionHealthSignal> signals)
    {
        foreach (var slot in channel.Calendar.Slots)
        {
            if (slot.Status != CalendarSlotStatus.Planned)
            {
                continue;
            }

            var overdueBy = nowUtc - slot.ScheduledAtUtc;
            if (overdueBy <= _options.MissedCadenceGrace)
            {
                continue;
            }

            signals.Add(new ProductionHealthSignal
            {
                Kind = ProductionHealthSignalKind.MissedPublishingCadence,
                DedupeKey = $"{ProductionHealthSignalKind.MissedPublishingCadence}:{slot.Id}",
                ChannelId = channel.Id,
                CalendarSlotId = slot.Id,
                Message =
                    $"Calendar slot {slot.Id} on channel {channel.Id} was scheduled for {slot.ScheduledAtUtc:O} " +
                    $"and is still Planned {overdueBy:g} past its scheduled time.",
                DetectedAtUtc = nowUtc
            });
        }
    }

    private void DetectQueueBacklog(DateTimeOffset nowUtc, List<ProductionHealthSignal> signals)
    {
        var pendingCount = _backlogProbe.GetPendingWorkflowStepCount();
        if (pendingCount <= _options.QueueBacklogThreshold)
        {
            return;
        }

        signals.Add(new ProductionHealthSignal
        {
            Kind = ProductionHealthSignalKind.QueueBacklogGrowth,
            // A single global condition, not per-entity, so it dedupes/re-arms as one signal.
            DedupeKey = ProductionHealthSignalKind.QueueBacklogGrowth.ToString(),
            Message =
                $"The workflow-step dispatch backlog is {pendingCount} pending job(s), " +
                $"above the configured threshold of {_options.QueueBacklogThreshold}.",
            DetectedAtUtc = nowUtc
        });
    }
}
