using AutoCast.Application.Workflow;
using AutoCast.Domain.Enums;

namespace AutoCast.Tests.Support.Fakes;

/// <summary>
/// A deterministic <see cref="IApprovalGateEvaluator"/> test double. Defaults to "no approval
/// required" for every mode/gate combination, so pre-existing tests written before
/// TASK-APPROVAL-01 introduced this dependency keep their original behavior unless a test opts in
/// to exercise gating via <see cref="RequireApprovalFor"/> or <see cref="AlwaysRequireApproval"/>.
/// </summary>
public sealed class FakeApprovalGateEvaluator : IApprovalGateEvaluator
{
    private readonly HashSet<ApprovalGate> _gatesRequiringApproval = [];

    /// <summary>
    /// When <see langword="true"/>, <see cref="IsApprovalRequired"/> always returns
    /// <see langword="true"/> regardless of <see cref="RequireApprovalFor"/>. Defaults to
    /// <see langword="false"/>.
    /// </summary>
    public bool AlwaysRequireApproval { get; set; }

    /// <summary>
    /// Marks the given gate as requiring approval on every subsequent call, independent of the
    /// <see cref="ApprovalMode"/> or per-channel flag passed in - use this to exercise a specific
    /// gate pausing without wiring up a real <see cref="Domain.Channels.ChannelProfile"/>.
    /// </summary>
    public FakeApprovalGateEvaluator RequireApprovalFor(ApprovalGate gate)
    {
        _gatesRequiringApproval.Add(gate);
        return this;
    }

    /// <inheritdoc />
    public bool IsApprovalRequired(ApprovalMode mode, ApprovalGate gate, bool gateEnabledForChannel) =>
        AlwaysRequireApproval || _gatesRequiringApproval.Contains(gate);
}
