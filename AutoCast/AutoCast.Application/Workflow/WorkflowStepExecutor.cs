using System.Diagnostics;
using AutoCast.Application.Abstractions;
using AutoCast.Application.Workflow.Diagnostics;
using AutoCast.Domain.Common;
using AutoCast.Domain.Enums;
using AutoCast.Domain.Productions;
using AutoCast.Providers.Common;
using Microsoft.Extensions.Logging;

namespace AutoCast.Application.Workflow;

/// <summary>
/// The idempotency-guarded <see cref="IWorkflowStepExecutor"/> implementation: loads the persisted
/// workflow execution owning the dispatched step, verifies the message still describes the step's
/// current attempt, runs the stage effect, and persists the outcome (EPIC-WF TASK-WF-04; see
/// docs/DEVELOPMENT.md "Workflow runtime" and GitHub issue #28, DISC-08).
/// </summary>
/// <remarks>
/// <para>
/// Dispatch transports may redeliver a message at least once and two workers may load the same
/// attempt concurrently, so this implementation applies two independent guards before persisting
/// anything: (1) the message's <see cref="WorkflowStepDispatchMessage.IdempotencyKey"/> must match
/// the key recomputed from the step's *current* attempt number - a mismatch means the attempt has
/// already moved on (e.g. it was retried) and the message is stale; (2) the step must currently be
/// <see cref="WorkflowStepStatus.Running"/> - any other status means the attempt already reached a
/// terminal outcome, whether from an earlier delivery of this same message or from a racing worker.
/// Both cases are treated as an already-handled no-op rather than re-running the stage effect. A
/// third guard operates at the database level: if two workers both pass the in-memory checks and
/// race to persist a completion for the same attempt, <see cref="IWorkflowExecutionRepository"/>'s
/// optimistic concurrency token detects the loser's stale read and raises
/// <see cref="ConcurrencyConflictException"/>, which this implementation treats the same way -
/// the winner's outcome stands and the loser does not retry the effect.
/// </para>
/// <para>
/// When the stage effect fails (EPIC-WF TASK-WF-05), <see cref="WorkflowRetryPolicy"/> maps the
/// failure's category and the step's attempt number to a retry decision *before* the outcome is
/// persisted, so the step's <see cref="WorkflowStep.Retryable"/> flag always reflects whether a
/// retry will actually be scheduled (rather than only whether the failure category is inherently
/// retryable) - a step that exhausts its attempts becomes terminally failed with
/// <c>Retryable = false</c> even though its last failure was transient. Only after the failure is
/// durably persisted is a retry scheduled via <see cref="IWorkflowRetryScheduler"/>, so a lost
/// concurrency race never double-schedules a retry.
/// </para>
/// <para>
/// While the stage effect runs, its cancellation token is registered with
/// <see cref="IWorkflowExecutionCancellationRegistry"/> (EPIC-WF TASK-WF-06) so a concurrent
/// <see cref="IWorkflowCancellationService.RequestCancellationAsync"/> call can interrupt it
/// cooperatively. Because <see cref="IWorkflowCancellationService"/> persists the execution as
/// cancelled *before* signalling, this implementation does not need to persist anything further
/// when it observes that signal - it simply stops. A stage effect that instead completes just as a
/// cancellation is requested (missing the in-process signal by a narrow margin) is still caught by
/// the database-level optimistic concurrency guard above: its outcome is discarded as a lost race,
/// never overwriting the already-persisted cancellation.
/// </para>
/// </remarks>
public sealed class WorkflowStepExecutor : IWorkflowStepExecutor
{
    private readonly IWorkflowExecutionRepository _repository;
    private readonly IWorkflowStageEffect _stageEffect;
    private readonly WorkflowRetryPolicy _retryPolicy;
    private readonly IWorkflowRetryScheduler _retryScheduler;
    private readonly IWorkflowExecutionCancellationRegistry _cancellationRegistry;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<WorkflowStepExecutor> _logger;

    /// <summary>
    /// Creates a <see cref="WorkflowStepExecutor"/>.
    /// </summary>
    /// <param name="repository">The repository used to load and persist the owning production.</param>
    /// <param name="stageEffect">The stage-specific effect invoked for an executable attempt.</param>
    /// <param name="retryPolicy">The policy used to decide whether a failed attempt should be retried.</param>
    /// <param name="retryScheduler">The scheduler used to durably schedule a decided-upon retry.</param>
    /// <param name="cancellationRegistry">
    /// The registry used to let a concurrent cancellation request interrupt the in-flight stage effect.
    /// </param>
    /// <param name="timeProvider">The clock used to timestamp the persisted outcome.</param>
    /// <param name="logger">The logger used for idempotency-guard and outcome diagnostics.</param>
    public WorkflowStepExecutor(
        IWorkflowExecutionRepository repository,
        IWorkflowStageEffect stageEffect,
        WorkflowRetryPolicy retryPolicy,
        IWorkflowRetryScheduler retryScheduler,
        IWorkflowExecutionCancellationRegistry cancellationRegistry,
        TimeProvider timeProvider,
        ILogger<WorkflowStepExecutor> logger)
    {
        ArgumentNullException.ThrowIfNull(repository);
        ArgumentNullException.ThrowIfNull(stageEffect);
        ArgumentNullException.ThrowIfNull(retryPolicy);
        ArgumentNullException.ThrowIfNull(retryScheduler);
        ArgumentNullException.ThrowIfNull(cancellationRegistry);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(logger);

        _repository = repository;
        _stageEffect = stageEffect;
        _retryPolicy = retryPolicy;
        _retryScheduler = retryScheduler;
        _cancellationRegistry = cancellationRegistry;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    /// <inheritdoc />
    public async Task ExecuteAsync(WorkflowStepDispatchMessage message, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(message);

        var production = await LoadProductionAsync(message, cancellationToken).ConfigureAwait(false);
        var execution = ResolveExecution(production, message);
        var step = ResolveStep(execution, message);

        // A single activity spans the idempotency guard, the stage effect, outcome persistence, and
        // retry scheduling below, so one trace follows this attempt from dispatch through execution
        // (TASK-OBS-02). When the dispatch transport propagated a parent trace context (Service Bus
        // application properties, or the in-process delivery's captured context), this activity is
        // already a child of it because the transport processor started its own bridging activity
        // before calling into this method; ActivitySource.StartActivity below picks that up as the
        // ambient parent automatically.
        using var activity = WorkflowTelemetry.StartStepActivity(
            WorkflowTelemetry.ActivityNames.Execute,
            production.Id,
            execution.Id,
            step.Id,
            step.Key,
            step.AttemptNumber);
        using var logScope = WorkflowLogScope.BeginStepScope(
            _logger, production.Id, execution.Id, step.Id, step.Key, step.AttemptNumber);

        var currentAttemptKey = WorkflowStepDispatchMessage.ComputeIdempotencyKey(
            production.Id,
            execution.Id,
            step.Key,
            step.AttemptNumber);

        if (!string.Equals(currentAttemptKey, message.IdempotencyKey, StringComparison.Ordinal))
        {
            activity?.SetTag(WorkflowTelemetry.Tags.Outcome, "stale-attempt");
            _logger.LogInformation(
                "Ignoring dispatch message for step {StepKey}: its idempotency key no longer matches the current attempt {AttemptNumber}.",
                message.StepKey,
                step.AttemptNumber);
            return;
        }

        if (step.Status != WorkflowStepStatus.Running)
        {
            activity?.SetTag(WorkflowTelemetry.Tags.Outcome, "already-terminal");
            _logger.LogInformation(
                "Ignoring dispatch message for step {StepKey} attempt {AttemptNumber}: it is already in terminal status {Status}.",
                step.Key,
                step.AttemptNumber,
                step.Status);
            return;
        }

        // Execution is genuinely starting now (the idempotency guards above passed), so this is the
        // right moment to measure how long the attempt waited in the dispatch transport (TASK-OBS-03)
        // and to start timing the full step attempt below - as opposed to timing a stale or
        // already-handled redelivery, which was never really "executed".
        WorkflowTelemetry.RecordQueueDelay(
            step.Key, (_timeProvider.GetUtcNow() - message.DispatchedAtUtc).TotalMilliseconds);
        var stepStopwatch = Stopwatch.StartNew();

        var effectCancellationToken = _cancellationRegistry.Register(execution.Id, cancellationToken);
        ProviderOutcome<WorkflowStageEffectResult> outcome;
        var stageEffectStopwatch = Stopwatch.StartNew();
        try
        {
            outcome = await _stageEffect.RunAsync(message, effectCancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            // Cancelled specifically via a concurrent IWorkflowCancellationService request, not the
            // ambient dispatch token. WorkflowCancellationService already persisted the execution and
            // step as cancelled before signalling, so there is nothing further to persist here.
            activity?.SetTag(WorkflowTelemetry.Tags.Outcome, WorkflowTelemetry.Outcomes.Cancelled);
            WorkflowTelemetry.RecordStepOutcome(
                step.Key, WorkflowTelemetry.Outcomes.Cancelled, stepStopwatch.Elapsed.TotalMilliseconds);
            _logger.LogInformation(
                "Stage effect for step {StepKey} attempt {AttemptNumber} observed a workflow cancellation request and stopped.",
                step.Key,
                step.AttemptNumber);
            return;
        }
        finally
        {
            stageEffectStopwatch.Stop();
            _cancellationRegistry.Unregister(execution.Id);

            var stageEffectElapsedMs = stageEffectStopwatch.Elapsed.TotalMilliseconds;
            WorkflowTelemetry.StageEffectDuration.Record(
                stageEffectElapsedMs, new KeyValuePair<string, object?>(WorkflowTelemetry.Tags.WorkflowStepKey, step.Key));
            activity?.SetTag("autocast.workflow.stage_effect.duration_ms", stageEffectElapsedMs);
            _logger.LogDebug(
                "Stage effect for step {StepKey} attempt {AttemptNumber} took {ElapsedMs} ms.",
                step.Key,
                step.AttemptNumber,
                stageEffectElapsedMs);
        }

        var completedAtUtc = _timeProvider.GetUtcNow();

        WorkflowRetryDecision? retryDecision = null;
        var stepOutcomeTag = WorkflowTelemetry.Outcomes.Succeeded;
        if (outcome.IsSuccess)
        {
            if (outcome.Value!.PausedForApproval)
            {
                // The stage effect itself already paused the step for approval (TASK-APPROVAL-01,
                // via StageApprovalGate): Production.WaitWorkflowStepForApproval already moved the
                // step to WaitingForApproval on this same, already-loaded production instance, so
                // completing it here would both be wrong and fail EnsureWorkCanContinue's active-
                // stage check. There is nothing further to do beyond persisting that pause below.
                activity?.SetTag(WorkflowTelemetry.Tags.Outcome, WorkflowTelemetry.Outcomes.WaitingForApproval);
                stepOutcomeTag = WorkflowTelemetry.Outcomes.WaitingForApproval;
            }
            else
            {
                activity?.SetTag(WorkflowTelemetry.Tags.Outcome, WorkflowTelemetry.Outcomes.Succeeded);
                production.CompleteWorkflowStep(execution.Id, step.Id, outcome.Value!.OutputAssetId, completedAtUtc);
            }
        }
        else
        {
            var failure = outcome.Failure!;
            retryDecision = _retryPolicy.Evaluate(failure, step.AttemptNumber);
            stepOutcomeTag = WorkflowTelemetry.Outcomes.Failed;
            activity?.SetTag(WorkflowTelemetry.Tags.Outcome, WorkflowTelemetry.Outcomes.Failed);
            activity?.SetTag("autocast.workflow_step.should_retry", retryDecision.ShouldRetry);
            activity?.SetStatus(ActivityStatusCode.Error, failure.Message);
            production.FailWorkflowStep(execution.Id, step.Id, failure.Message, retryDecision.ShouldRetry, completedAtUtc);
        }

        try
        {
            await _repository.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (ConcurrencyConflictException ex)
        {
            // Not recorded on StepDuration/StepAttempts: this attempt's outcome was never actually
            // persisted, so it is not a genuine terminal outcome from a metrics standpoint - the
            // worker that won the race records the outcome that actually stuck.
            activity?.SetTag(WorkflowTelemetry.Tags.Outcome, "lost-concurrency-race");
            _logger.LogInformation(
                ex,
                "Lost the race to persist the outcome of step {StepKey} attempt {AttemptNumber}; another worker already progressed it.",
                step.Key,
                step.AttemptNumber);
            return;
        }

        WorkflowTelemetry.RecordStepOutcome(step.Key, stepOutcomeTag, stepStopwatch.Elapsed.TotalMilliseconds);

        if (retryDecision is { ShouldRetry: true } decision)
        {
            var retryRequest = WorkflowRetryRequest.Create(production.Id, execution.Id, step.Key, step.InputAssetId);
            await _retryScheduler.ScheduleRetryAsync(retryRequest, decision.Delay, cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task<Production> LoadProductionAsync(WorkflowStepDispatchMessage message, CancellationToken cancellationToken)
    {
        Production? production;
        try
        {
            production = await _repository
                .FindByWorkflowExecutionIdAsync(message.WorkflowExecutionId, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            throw new WorkflowStepDispatchException(
                "Failed to load the workflow execution for the dispatched step.", isPermanent: false, ex);
        }

        return production
            ?? throw new WorkflowStepDispatchException(
                $"Workflow execution '{message.WorkflowExecutionId}' does not exist.", isPermanent: true);
    }

    private static WorkflowExecution ResolveExecution(Production production, WorkflowStepDispatchMessage message)
    {
        try
        {
            return production.GetWorkflow(message.WorkflowExecutionId);
        }
        catch (DomainRuleViolationException ex)
        {
            throw new WorkflowStepDispatchException(ex.Message, isPermanent: true, ex);
        }
    }

    private static WorkflowStep ResolveStep(WorkflowExecution execution, WorkflowStepDispatchMessage message) =>
        execution.Steps.SingleOrDefault(candidate => candidate.Id == message.WorkflowStepId)
        ?? throw new WorkflowStepDispatchException(
            $"Workflow step '{message.WorkflowStepId}' does not belong to execution '{execution.Id}'.",
            isPermanent: true);
}
