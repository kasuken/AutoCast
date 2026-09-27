using AutoCast.Domain.Enums;
using AutoCast.Domain.Productions;

namespace AutoCast.Application.Workflow;

/// <summary>
/// A generic seam for pausing a running workflow step for human approval and later recording the
/// reviewer's decision (EPIC-WF TASK-WF-08).
/// </summary>
/// <remarks>
/// This service composes <see cref="Production"/>'s existing approval surface
/// (<see cref="Production.RequestApproval"/>, <see cref="Production.WaitWorkflowStepForApproval"/>,
/// <see cref="Production.DecideApproval"/>, and the additive
/// <see cref="Production.FailWorkflowStepAfterApprovalRejection"/>) rather than mutating
/// <see cref="WorkflowExecution"/> or <see cref="WorkflowStep"/> directly, matching how
/// <see cref="Production.RetryFailedWorkflowStep"/> and <c>CancelWorkflow</c> are exposed. It does
/// not decide *which* steps require approval - a caller (typically a stage-specific
/// <see cref="IWorkflowStageEffect"/>, or an out-of-band reviewer-facing entry point) calls
/// <see cref="RequestApprovalAsync"/> while the step is running to pause it, and later calls
/// <see cref="RecordDecisionAsync"/> once a reviewer has decided.
/// </remarks>
public interface IApprovalGateService
{
    /// <summary>
    /// Requests approval for the given artifact version and pauses the running workflow step that
    /// produced it until the approval is decided.
    /// </summary>
    /// <param name="workflowExecutionId">The workflow execution that owns the running step.</param>
    /// <param name="stepId">The running step to pause.</param>
    /// <param name="gate">Which artifact the approval reviews.</param>
    /// <param name="artifactVersion">The version of the artifact under review.</param>
    /// <param name="requestedByUserId">
    /// The identifier of the user on whose behalf the approval is requested; must own the channel
    /// that owns the production.
    /// </param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The newly created, pending <see cref="Approval"/>.</returns>
    /// <exception cref="InvalidOperationException">The workflow execution was not found.</exception>
    /// <exception cref="UnauthorizedAccessException">
    /// <paramref name="requestedByUserId"/> does not own the channel that owns the production.
    /// </exception>
    /// <exception cref="Domain.Common.DomainRuleViolationException">
    /// The step is not currently running, or an approval is already pending for this artifact
    /// version.
    /// </exception>
    Task<Approval> RequestApprovalAsync(
        Guid workflowExecutionId,
        Guid stepId,
        ApprovalGate gate,
        int artifactVersion,
        string requestedByUserId,
        CancellationToken cancellationToken);

    /// <summary>
    /// Records a reviewer's decision for the workflow step currently waiting on approval, resuming
    /// it on approval or terminally failing it as non-retryable on rejection.
    /// </summary>
    /// <param name="workflowExecutionId">The workflow execution that owns the waiting step.</param>
    /// <param name="stepId">The waiting step the decision applies to.</param>
    /// <param name="approved"><see langword="true"/> to approve; <see langword="false"/> to reject.</param>
    /// <param name="actorUserId">
    /// The identifier of the reviewing user; must own the channel that owns the production.
    /// </param>
    /// <param name="decisionIdempotencyKey">
    /// A caller-supplied key identifying this exact decision (for example, a hash of the step and
    /// decision), included for request tracing and logging. Duplicate-decision suppression itself
    /// is enforced by the domain's one-shot <see cref="Approval"/> decision guard together with
    /// optimistic concurrency, so this key does not need a separate persisted lookup table.
    /// </param>
    /// <param name="reason">
    /// An optional human-readable reason for the decision. When rejecting without an explicit
    /// reason, a generic reason naming <paramref name="actorUserId"/> is recorded instead, since the
    /// domain requires a non-blank failure reason.
    /// </param>
    /// <param name="isRegenerationRequest">
    /// <see langword="true"/> when this rejection is a "request regeneration" rather than an
    /// outright kill (TASK-APPROVAL-02): <paramref name="reason"/> is stored tagged with
    /// <see cref="RegenerationRequest.ReasonPrefix"/> so it can later be told apart from a plain
    /// rejection (see <see cref="RegenerationRequest"/>). The domain does not model regeneration as
    /// a distinct decision or resumption path, so this still terminally, non-retryably fails the
    /// waiting step exactly like any other rejection; only the recorded reason differs.
    /// Must not be combined with <paramref name="approved"/> set to <see langword="true"/>.
    /// </param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// The outcome of recording the decision - approved, rejected, or a clean no-op when the step is
    /// no longer the production's pending approval (already decided, or superseded by a concurrent
    /// cancellation).
    /// </returns>
    /// <exception cref="ArgumentException">
    /// <paramref name="isRegenerationRequest"/> is <see langword="true"/> while
    /// <paramref name="approved"/> is also <see langword="true"/>.
    /// </exception>
    /// <exception cref="InvalidOperationException">The workflow execution was not found.</exception>
    /// <exception cref="UnauthorizedAccessException">
    /// <paramref name="actorUserId"/> does not own the channel that owns the production.
    /// </exception>
    Task<ApprovalDecisionResult> RecordDecisionAsync(
        Guid workflowExecutionId,
        Guid stepId,
        bool approved,
        string actorUserId,
        string decisionIdempotencyKey,
        string? reason,
        CancellationToken cancellationToken,
        bool isRegenerationRequest = false);
}
