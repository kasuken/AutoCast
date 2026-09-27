using AutoCast.Domain.Channels;
using AutoCast.Domain.Enums;
using AutoCast.Domain.Productions;

namespace AutoCast.Application.Workflow;

/// <summary>
/// The seam a stage's <see cref="IWorkflowStepHandler"/> calls, right after it decides its artifact
/// is ready, to evaluate the owning channel's approval policy and - if required - pause the still
/// <c>Running</c> dispatched step for a human decision (TASK-APPROVAL-01).
/// </summary>
/// <remarks>
/// This composes <see cref="IApprovalGateEvaluator"/> (the pure policy decision) with
/// <see cref="Production.RequestApproval"/> and <see cref="Production.WaitWorkflowStepForApproval"/>
/// directly - not <see cref="IApprovalGateService"/>, which loads its own copy of the production and
/// calls <see cref="Abstractions.IWorkflowExecutionRepository.SaveChangesAsync"/> itself. A handler
/// must not call <c>SaveChangesAsync</c> (see <see cref="IWorkflowStepHandler"/>'s remarks):
/// <see cref="WorkflowStepExecutor"/> persists a handler's writes and the step's own
/// completion/pause together, in one save, immediately after the effect returns. When no approval
/// is required (Full Auto, or the gate is off in Review Mode), this call does nothing and the stage
/// proceeds exactly as it did before this gate existed.
/// </remarks>
public static class StageApprovalGate
{
    /// <summary>
    /// Evaluates whether <paramref name="gate"/> requires approval for the given artifact version
    /// and, if so, requests it and pauses the dispatched step.
    /// </summary>
    /// <param name="evaluator">The pure policy decision.</param>
    /// <param name="production">The already-loaded production that owns the running step.</param>
    /// <param name="profile">The owning channel's profile (approval mode and per-gate flags).</param>
    /// <param name="workflowExecutionId">The workflow execution that owns the running step.</param>
    /// <param name="stepId">The running step to pause when approval is required.</param>
    /// <param name="gate">Which artifact the approval would review.</param>
    /// <param name="artifactVersion">The version of the artifact under review.</param>
    /// <param name="requestedByUserId">
    /// The identifier recorded as having requested the approval - the channel owner, since this is
    /// a system-initiated pause rather than a specific reviewer's own action.
    /// </param>
    /// <param name="nowUtc">The UTC time of the request/pause.</param>
    /// <returns>
    /// <see langword="true"/> when approval was required and the step is now paused
    /// (<see cref="WorkflowStageEffectResult.PausedForApproval"/> should be set on the handler's
    /// returned result); <see langword="false"/> when no approval was required and the stage should
    /// proceed exactly as it always has.
    /// </returns>
    public static bool RequestIfRequired(
        IApprovalGateEvaluator evaluator,
        Production production,
        ChannelProfile profile,
        Guid workflowExecutionId,
        Guid stepId,
        ApprovalGate gate,
        int artifactVersion,
        string requestedByUserId,
        DateTimeOffset nowUtc)
    {
        ArgumentNullException.ThrowIfNull(evaluator);
        ArgumentNullException.ThrowIfNull(production);
        ArgumentNullException.ThrowIfNull(profile);

        if (!evaluator.IsApprovalRequired(profile.ApprovalMode, gate, profile.IsGateEnabled(gate)))
        {
            return false;
        }

        var approval = production.RequestApproval(gate, artifactVersion, requestedByUserId, nowUtc);
        production.WaitWorkflowStepForApproval(workflowExecutionId, stepId, approval.Id, nowUtc);
        return true;
    }
}
