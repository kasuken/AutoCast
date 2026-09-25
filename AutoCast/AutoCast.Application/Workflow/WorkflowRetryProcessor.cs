using AutoCast.Application.Abstractions;
using AutoCast.Domain.Common;
using AutoCast.Domain.Enums;
using AutoCast.Domain.Productions;
using Microsoft.Extensions.Logging;

namespace AutoCast.Application.Workflow;

/// <summary>
/// The <see cref="IWorkflowRetryProcessor"/> implementation: starts the next attempt of a
/// previously failed, retryable workflow step and redispatches it for execution (EPIC-WF
/// TASK-WF-05; see docs/DEVELOPMENT.md "Workflow runtime" and GitHub issue #28, DISC-08).
/// </summary>
/// <remarks>
/// A scheduled retry may run after the production has moved on for an unrelated reason (the
/// production was cancelled, or - if the underlying scheduler ever redelivers - another delivery
/// of the same scheduled retry already started the next attempt). Both cases surface as
/// <see cref="DomainRuleViolationException"/> from <see cref="Production.RetryFailedWorkflowStep"/>
/// and are treated as an already-handled no-op, matching <see cref="WorkflowStepExecutor"/>'s
/// idempotency guard philosophy. A concurrent writer winning the race to persist first is
/// likewise treated as a no-op via <see cref="ConcurrencyConflictException"/>.
/// </remarks>
public sealed class WorkflowRetryProcessor : IWorkflowRetryProcessor
{
    private readonly IWorkflowExecutionRepository _repository;
    private readonly IWorkflowStepDispatcher _dispatcher;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<WorkflowRetryProcessor> _logger;

    /// <summary>
    /// Creates a <see cref="WorkflowRetryProcessor"/>.
    /// </summary>
    /// <param name="repository">The repository used to load and persist the owning production.</param>
    /// <param name="dispatcher">The dispatcher used to redispatch the newly started attempt.</param>
    /// <param name="timeProvider">The clock used to timestamp the retry.</param>
    /// <param name="logger">The logger used for no-op and outcome diagnostics.</param>
    public WorkflowRetryProcessor(
        IWorkflowExecutionRepository repository,
        IWorkflowStepDispatcher dispatcher,
        TimeProvider timeProvider,
        ILogger<WorkflowRetryProcessor> logger)
    {
        ArgumentNullException.ThrowIfNull(repository);
        ArgumentNullException.ThrowIfNull(dispatcher);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(logger);

        _repository = repository;
        _dispatcher = dispatcher;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    /// <inheritdoc />
    public async Task ProcessRetryAsync(WorkflowRetryRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        var production = await _repository
            .FindByProductionIdAsync(request.ProductionId, CancellationToken.None)
            .ConfigureAwait(false);
        if (production is null)
        {
            _logger.LogWarning(
                "Ignoring scheduled retry for step {StepKey}: production {ProductionId} no longer exists.",
                request.StepKey,
                request.ProductionId);
            return;
        }

        WorkflowStep retryStep;
        try
        {
            // Explicitly refuse to schedule new work for a cancelled execution rather than relying
            // solely on the DomainRuleViolationException raised deeper inside RetryFailedWorkflowStep
            // (EPIC-WF TASK-WF-06): CancelWorkflow only cancels the execution, it does not change the
            // production's own State, so this check is the orchestrator's explicit acknowledgement of
            // that cancellation rather than an incidental side effect of an unrelated guard.
            var execution = production.GetWorkflow(request.WorkflowExecutionId);
            if (execution.Status == WorkflowExecutionStatus.Cancelled)
            {
                _logger.LogInformation(
                    "Refusing to schedule a retry for step {StepKey}: workflow execution {WorkflowExecutionId} was cancelled.",
                    request.StepKey,
                    request.WorkflowExecutionId);
                return;
            }

            retryStep = production.RetryFailedWorkflowStep(
                request.WorkflowExecutionId, request.StepKey, _timeProvider.GetUtcNow(), request.InputAssetId);
        }
        catch (DomainRuleViolationException ex)
        {
            _logger.LogInformation(
                ex,
                "Ignoring scheduled retry for step {StepKey} on production {ProductionId}: {Reason}",
                request.StepKey,
                request.ProductionId,
                ex.Message);
            return;
        }

        var message = WorkflowStepDispatchMessage.Create(
            production.Id,
            request.WorkflowExecutionId,
            retryStep.Id,
            retryStep.Key,
            retryStep.AttemptNumber,
            retryStep.InputAssetId,
            _timeProvider.GetUtcNow());

        try
        {
            await _repository.SaveChangesAsync(CancellationToken.None).ConfigureAwait(false);
        }
        catch (ConcurrencyConflictException ex)
        {
            _logger.LogInformation(
                ex,
                "Lost the race to persist the retry attempt for step {StepKey} on production {ProductionId}; another worker already progressed it.",
                request.StepKey,
                request.ProductionId);
            return;
        }

        await _dispatcher.DispatchAsync(message, CancellationToken.None).ConfigureAwait(false);
    }
}
