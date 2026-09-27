using AutoCast.Domain.Enums;

namespace AutoCast.Application.Workflow;

/// <summary>
/// A pure decision service (TASK-APPROVAL-01): given a channel's <see cref="ApprovalMode"/> and a
/// specific gate's current on/off flag, decides whether that gate requires human approval before
/// the production advances past it.
/// </summary>
/// <remarks>
/// This service makes no I/O and holds no state - it is a direct implementation of DISC-03's
/// policy table, kept separate from <see cref="ChannelProfileSettings"/> lookups and from actually
/// pausing a workflow step (see <see cref="StageApprovalGate"/>) so the policy itself is trivially
/// unit-testable across every mode/gate combination.
/// </remarks>
public interface IApprovalGateEvaluator
{
    /// <summary>
    /// Decides whether the given gate currently requires approval.
    /// </summary>
    /// <param name="mode">The channel's current approval mode.</param>
    /// <param name="gate">The gate being evaluated.</param>
    /// <param name="gateEnabledForChannel">
    /// The channel's current per-gate flag for <paramref name="gate"/> (ignored when
    /// <paramref name="mode"/> is <see cref="ApprovalMode.FullAuto"/>, per DISC-03).
    /// </param>
    /// <returns>
    /// <see langword="true"/> when the production must pause for a human decision before
    /// continuing past <paramref name="gate"/>; otherwise <see langword="false"/>.
    /// </returns>
    bool IsApprovalRequired(ApprovalMode mode, ApprovalGate gate, bool gateEnabledForChannel);
}
