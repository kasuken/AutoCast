using AutoCast.Domain.Enums;

namespace AutoCast.Application.Workflow;

/// <summary>
/// The <see cref="IApprovalGateEvaluator"/> implementation of DISC-03's default approval policy
/// (TASK-APPROVAL-01).
/// </summary>
/// <remarks>
/// <see cref="ApprovalMode.FullAuto"/> "overrides gates": every gate short-circuits to "no approval
/// required" regardless of its individual on/off value, and switching back to
/// <see cref="ApprovalMode.ReviewMode"/> makes the per-gate flags apply again exactly as configured
/// - this method reads both inputs fresh on every call and holds nothing across calls, so a
/// mid-flight channel-configuration change naturally only affects evaluations that happen after it.
/// </remarks>
public sealed class ApprovalGateEvaluator : IApprovalGateEvaluator
{
    /// <inheritdoc />
    public bool IsApprovalRequired(ApprovalMode mode, ApprovalGate gate, bool gateEnabledForChannel)
    {
        if (!Enum.IsDefined(mode))
        {
            throw new ArgumentOutOfRangeException(nameof(mode));
        }

        if (!Enum.IsDefined(gate))
        {
            throw new ArgumentOutOfRangeException(nameof(gate));
        }

        return mode == ApprovalMode.ReviewMode && gateEnabledForChannel;
    }
}
