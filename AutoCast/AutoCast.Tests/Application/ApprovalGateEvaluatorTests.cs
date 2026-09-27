using AutoCast.Application.Workflow;
using AutoCast.Domain.Enums;

namespace AutoCast.Tests.Application;

/// <summary>
/// Unit tests for <see cref="ApprovalGateEvaluator"/> (TASK-APPROVAL-01), covering every
/// <see cref="ApprovalMode"/>/<see cref="ApprovalGate"/> combination against DISC-03's policy:
/// Full Auto never pauses regardless of the per-gate flag, and Review Mode follows the flag
/// exactly, for every gate.
/// </summary>
public sealed class ApprovalGateEvaluatorTests
{
    private readonly ApprovalGateEvaluator _evaluator = new();

    public static IEnumerable<object[]> AllGates =>
        Enum.GetValues<ApprovalGate>().Select(gate => new object[] { gate });

    [Theory]
    [MemberData(nameof(AllGates))]
    public void IsApprovalRequired_InFullAuto_IsFalse_RegardlessOfGateFlag(ApprovalGate gate)
    {
        Assert.False(_evaluator.IsApprovalRequired(ApprovalMode.FullAuto, gate, gateEnabledForChannel: true));
        Assert.False(_evaluator.IsApprovalRequired(ApprovalMode.FullAuto, gate, gateEnabledForChannel: false));
    }

    [Theory]
    [MemberData(nameof(AllGates))]
    public void IsApprovalRequired_InReviewMode_MatchesTheGateFlagExactly(ApprovalGate gate)
    {
        Assert.True(_evaluator.IsApprovalRequired(ApprovalMode.ReviewMode, gate, gateEnabledForChannel: true));
        Assert.False(_evaluator.IsApprovalRequired(ApprovalMode.ReviewMode, gate, gateEnabledForChannel: false));
    }

    [Fact]
    public void IsApprovalRequired_ReadsBothInputsFreshOnEveryCall_SoAConfigurationChangeAppliesImmediately()
    {
        // Simulates DISC-03's "mid-flight config change" guarantee at the evaluator level: since
        // the evaluator holds no state, flipping the flag between two calls changes the very next
        // answer without anything else needing to be reset.
        var gateEnabled = true;
        Assert.True(_evaluator.IsApprovalRequired(ApprovalMode.ReviewMode, ApprovalGate.Script, gateEnabled));

        gateEnabled = false;
        Assert.False(_evaluator.IsApprovalRequired(ApprovalMode.ReviewMode, ApprovalGate.Script, gateEnabled));

        // Switching to Full Auto immediately overrides the flag again, without needing it cleared.
        gateEnabled = true;
        Assert.False(_evaluator.IsApprovalRequired(ApprovalMode.FullAuto, ApprovalGate.Script, gateEnabled));

        // And switching back to Review Mode makes the (still-enabled) flag apply again.
        Assert.True(_evaluator.IsApprovalRequired(ApprovalMode.ReviewMode, ApprovalGate.Script, gateEnabled));
    }

    [Fact]
    public void IsApprovalRequired_WithUndefinedMode_Throws()
    {
        Assert.Throws<ArgumentOutOfRangeException>(
            () => _evaluator.IsApprovalRequired((ApprovalMode)999, ApprovalGate.Script, gateEnabledForChannel: true));
    }

    [Fact]
    public void IsApprovalRequired_WithUndefinedGate_Throws()
    {
        Assert.Throws<ArgumentOutOfRangeException>(
            () => _evaluator.IsApprovalRequired(ApprovalMode.ReviewMode, (ApprovalGate)999, gateEnabledForChannel: true));
    }
}
