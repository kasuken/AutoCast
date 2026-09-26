using AutoCast.Application.Abstractions;
using AutoCast.Application.Workflow.Diagnostics;
using AutoCast.Domain.Common;
using AutoCast.Domain.Enums;
using AutoCast.Domain.Productions;
using Microsoft.Extensions.Logging;

namespace AutoCast.Application.Workflow;

/// <summary>
/// The <see cref="IWorkflowStepRetryCommand"/> implementation: verifies the actor owns the
/// production and the given step is the production's current failed, retryable step, persists the
/// retry via <see cref="Production.RetryFailedWorkflowStep"/>, and re-dispatches the new attempt
/// so the Hangfire orchestrator does not need to separately notice the retry (EPIC-WF TASK-WF-07).
/// </summary>
/// <remarks>
/// Double-dispatch of a duplicate retry request is prevented structurally rather than by a
/// separate idempotency table: dispatch only happens strictly after
/// <see cref="IWorkflowExecutionRepository.SaveChangesAsync"/> succeeds, so a concurrent duplicate
/// request that loses the optimistic-concurrency race throws
/// <see cref="ConcurrencyConflictException"/> before ever reaching the dispatch call. A sequential
/// duplicate request (the first retry already completed and saved before the second arrives)
/// re-observes that the step is no longer the production's current failed step and is rejected
/// with <see cref="WorkflowStepNotRetryableException"/> instead.
/// </remarks>
public sealed class WorkflowStepRetryCommand : IWorkflowStepRetryCommand
{
    private readonly IWorkflowExecutionRepository _repository;
    private readonly IChannelRepository _channelRepository;
    private readonly IWorkflowStepDispatcher _dispatcher;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<WorkflowStepRetryCommand> _logger;

    /// <summary>
    /// Creates a <see cref="WorkflowStepRetryCommand"/>.
    /// </summary>
    /// <param name="repository">The repository used to load and persist the owning production.</param>
    /// <param name="channelRepository">The repository used to authorize the acting user.</param>
    /// <param name="dispatcher">The dispatcher used to re-enqueue the retried attempt.</param>
    /// <param name="timeProvider">The clock used to timestamp the retry.</param>
    /// <param name="logger">The logger used for outcome diagnostics.</param>
    public WorkflowStepRetryCommand(
        IWorkflowExecutionRepository repository,
        IChannelRepository channelRepository,
        IWorkflowStepDispatcher dispatcher,
        TimeProvider timeProvider,
        ILogger<WorkflowStepRetryCommand> logger)
    {
        ArgumentNullException.ThrowIfNull(repository);
        ArgumentNullException.ThrowIfNull(channelRepository);
        ArgumentNullException.ThrowIfNull(dispatcher);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(logger);

        _repository = repository;
        _channelRepository = channelRepository;
        _dispatcher = dispatcher;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    /// <inheritdoc />
    public async Task<WorkflowStep> ExecuteAsync(
        Guid productionId,
        Guid workflowExecutionId,
        Guid stepId,
        string actorUserId,
        CancellationToken cancellationToken)
    {
        var production = await _repository
            .FindByProductionIdAsync(productionId, cancellationToken)
            .ConfigureAwait(false);
        if (production is null)
        {
            throw new InvalidOperationException($"Production '{productionId}' does not exist.");
        }

        await ProductionOwnershipGuard.EnsureOwnerAsync(_channelRepository, production, actorUserId, cancellationToken)
            .ConfigureAwait(false);

        WorkflowExecution execution;
        try
        {
            execution = production.GetWorkflow(workflowExecutionId);
        }
        catch (DomainRuleViolationException ex)
        {
            throw new WorkflowStepNotRetryableException(
                $"Workflow execution '{workflowExecutionId}' does not belong to production '{productionId}': {ex.Message}");
        }

        var failedStep = execution.Steps.SingleOrDefault(step => step.Id == stepId);
        if (failedStep is null ||
            production.FailedWorkflowStepId != stepId ||
            failedStep.Status != WorkflowStepStatus.Failed ||
            !failedStep.Retryable)
        {
            throw new WorkflowStepNotRetryableException(
                $"Workflow step '{stepId}' is not the production's current failed, retryable step. " +
                "It may have already been retried, or is not currently failed.");
        }

        var timestamp = _timeProvider.GetUtcNow();
        WorkflowStep retryStep;
        try
        {
            retryStep = production.RetryFailedWorkflowStep(
                workflowExecutionId,
                failedStep.Key,
                timestamp,
                failedStep.InputAssetId);
        }
        catch (DomainRuleViolationException ex)
        {
            throw new WorkflowStepNotRetryableException($"Workflow step '{stepId}' could not be retried: {ex.Message}");
        }

        await _repository.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        var message = WorkflowStepDispatchMessage.Create(
            productionId,
            workflowExecutionId,
            retryStep.Id,
            retryStep.Key,
            retryStep.AttemptNumber,
            retryStep.InputAssetId,
            timestamp);
        await _dispatcher.DispatchAsync(message, cancellationToken).ConfigureAwait(false);

        // A user-initiated retry (as opposed to WorkflowRetryProcessor's Hangfire-scheduled retries)
        // still counts toward the same per-stage retry rate (TASK-OBS-03).
        WorkflowTelemetry.RecordRetryAttempt(retryStep.Key, WorkflowTelemetry.RetryOutcomes.Redispatched);

        _logger.LogInformation(
            "Retried workflow step {StepKey} (attempt {AttemptNumber}) for production {ProductionId} at the " +
            "request of user {ActorUserId}.",
            retryStep.Key,
            retryStep.AttemptNumber,
            productionId,
            actorUserId);

        return retryStep;
    }
}
