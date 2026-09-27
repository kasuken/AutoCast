using AutoCast.Application.Abstractions;
using AutoCast.Domain.Common;
using AutoCast.Domain.Enums;
using AutoCast.Domain.Productions;
using Microsoft.Extensions.Logging;

namespace AutoCast.Application.Workflow;

/// <summary>
/// The <see cref="IApprovalGateService"/> implementation (EPIC-WF TASK-WF-08).
/// </summary>
/// <remarks>
/// <para>
/// <see cref="RecordDecisionAsync"/> composes two domain calls within a single load/save cycle on
/// rejection: <see cref="Production.DecideApproval"/> records the rejection, then the additive
/// <see cref="Production.FailWorkflowStepAfterApprovalRejection"/> terminally fails the waiting
/// step as non-retryable, since the domain does not model a distinct "rejected" workflow status.
/// </para>
/// <para>
/// Duplicate decisions - the same reviewer double-clicking, or a redelivered notification - are
/// rejected as a clean <see cref="ApprovalDecisionOutcome.NoLongerPending"/> no-op rather than an
/// unhandled exception: this implementation checks that the step is still the production's current
/// pending approval *before* calling into the domain, and <see cref="Approval"/>'s own one-shot
/// decision guard (<see cref="DomainRuleViolationException"/> when already decided) is treated the
/// same way as a defense-in-depth fallback. A concurrent cancellation racing an in-flight decision
/// is handled the same way: whichever writer's <see cref="IWorkflowExecutionRepository.SaveChangesAsync"/>
/// commits first wins, and the loser's <see cref="ConcurrencyConflictException"/> is treated as
/// "no longer pending" rather than propagated - matching how a sequential duplicate decision is
/// handled, since both are the same class of "this step already moved on" race.
/// </para>
/// </remarks>
public sealed class ApprovalGateService : IApprovalGateService
{
    private readonly IWorkflowExecutionRepository _repository;
    private readonly IChannelRepository _channelRepository;
    private readonly IWorkflowStepDispatcher _dispatcher;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<ApprovalGateService> _logger;

    /// <summary>
    /// Creates an <see cref="ApprovalGateService"/>.
    /// </summary>
    /// <param name="repository">The repository used to load and persist the owning production.</param>
    /// <param name="channelRepository">The repository used to authorize the acting user.</param>
    /// <param name="dispatcher">The dispatcher used to re-enqueue a step resumed after approval.</param>
    /// <param name="timeProvider">The clock used to timestamp requests and decisions.</param>
    /// <param name="logger">The logger used for outcome diagnostics.</param>
    public ApprovalGateService(
        IWorkflowExecutionRepository repository,
        IChannelRepository channelRepository,
        IWorkflowStepDispatcher dispatcher,
        TimeProvider timeProvider,
        ILogger<ApprovalGateService> logger)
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
    public async Task<Approval> RequestApprovalAsync(
        Guid workflowExecutionId,
        Guid stepId,
        ApprovalGate gate,
        int artifactVersion,
        string requestedByUserId,
        CancellationToken cancellationToken)
    {
        var production = await LoadProductionAsync(workflowExecutionId, cancellationToken).ConfigureAwait(false);
        await ProductionOwnershipGuard.EnsureOwnerAsync(_channelRepository, production, requestedByUserId, cancellationToken)
            .ConfigureAwait(false);

        var timestamp = _timeProvider.GetUtcNow();
        var approval = production.RequestApproval(gate, artifactVersion, requestedByUserId, timestamp);
        production.WaitWorkflowStepForApproval(workflowExecutionId, stepId, approval.Id, timestamp);

        await _repository.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        _logger.LogInformation(
            "Workflow step {StepId} in execution {WorkflowExecutionId} is now waiting for {Gate} approval " +
            "(artifact version {ArtifactVersion}).",
            stepId,
            workflowExecutionId,
            gate,
            artifactVersion);

        return approval;
    }

    /// <inheritdoc />
    public async Task<ApprovalDecisionResult> RecordDecisionAsync(
        Guid workflowExecutionId,
        Guid stepId,
        bool approved,
        string actorUserId,
        string decisionIdempotencyKey,
        string? reason,
        CancellationToken cancellationToken,
        bool isRegenerationRequest = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(decisionIdempotencyKey);
        if (isRegenerationRequest && approved)
        {
            throw new ArgumentException(
                "A regeneration request is a rejection; it cannot be combined with an approval.", nameof(isRegenerationRequest));
        }

        var production = await LoadProductionAsync(workflowExecutionId, cancellationToken).ConfigureAwait(false);
        await ProductionOwnershipGuard.EnsureOwnerAsync(_channelRepository, production, actorUserId, cancellationToken)
            .ConfigureAwait(false);

        if (production.State != ProductionState.WaitingForApproval || production.PendingApprovalWorkflowStepId != stepId)
        {
            LogNoLongerPending(decisionIdempotencyKey, stepId);
            return new ApprovalDecisionResult(ApprovalDecisionOutcome.NoLongerPending, null);
        }

        var approvalId = production.PendingApprovalId!.Value;
        var timestamp = _timeProvider.GetUtcNow();
        var decision = approved ? ApprovalDecision.Approved : ApprovalDecision.Rejected;
        var decisionReason = isRegenerationRequest
            ? RegenerationRequest.FormatReason(reason)
            : approved ? reason : reason ?? $"Rejected by user {actorUserId}.";

        try
        {
            production.DecideApproval(approvalId, decision, actorUserId, decisionReason, timestamp);
            if (!approved)
            {
                production.FailWorkflowStepAfterApprovalRejection(workflowExecutionId, stepId, approvalId, decisionReason!, timestamp);
            }
        }
        catch (DomainRuleViolationException ex)
        {
            _logger.LogInformation(
                ex,
                "Ignoring approval decision {DecisionIdempotencyKey} for workflow step {StepId}: {Reason}",
                decisionIdempotencyKey,
                stepId,
                ex.Message);
            return new ApprovalDecisionResult(ApprovalDecisionOutcome.NoLongerPending, null);
        }

        try
        {
            await _repository.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (ConcurrencyConflictException ex)
        {
            _logger.LogInformation(
                ex,
                "Lost the race to persist approval decision {DecisionIdempotencyKey} for workflow step {StepId}; " +
                "another worker already changed the production since it was loaded.",
                decisionIdempotencyKey,
                stepId);
            return new ApprovalDecisionResult(ApprovalDecisionOutcome.NoLongerPending, null);
        }

        var step = production.GetWorkflow(workflowExecutionId).Steps.Single(candidate => candidate.Id == stepId);
        if (approved)
        {
            var message = WorkflowStepDispatchMessage.Create(
                production.Id,
                workflowExecutionId,
                step.Id,
                step.Key,
                step.AttemptNumber,
                step.InputAssetId,
                timestamp);
            await _dispatcher.DispatchAsync(message, cancellationToken).ConfigureAwait(false);
        }

        _logger.LogInformation(
            "Recorded {Outcome} decision {DecisionIdempotencyKey} for workflow step {StepId} by user {ActorUserId}.",
            decision,
            decisionIdempotencyKey,
            stepId,
            actorUserId);

        return new ApprovalDecisionResult(
            approved ? ApprovalDecisionOutcome.Approved : ApprovalDecisionOutcome.Rejected,
            step);
    }

    private void LogNoLongerPending(string decisionIdempotencyKey, Guid stepId) =>
        _logger.LogInformation(
            "Ignoring approval decision {DecisionIdempotencyKey} for workflow step {StepId}: it is no longer the " +
            "production's currently pending approval step (already decided, cancelled, or superseded).",
            decisionIdempotencyKey,
            stepId);

    private async Task<Production> LoadProductionAsync(Guid workflowExecutionId, CancellationToken cancellationToken)
    {
        var production = await _repository
            .FindByWorkflowExecutionIdAsync(workflowExecutionId, cancellationToken)
            .ConfigureAwait(false);

        return production
            ?? throw new InvalidOperationException($"Workflow execution '{workflowExecutionId}' does not exist.");
    }
}
