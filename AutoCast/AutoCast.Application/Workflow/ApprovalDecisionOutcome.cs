namespace AutoCast.Application.Workflow;

/// <summary>
/// The outcome of recording an approval decision via <see cref="IApprovalGateService.RecordDecisionAsync"/>.
/// </summary>
public enum ApprovalDecisionOutcome
{
    /// <summary>
    /// The approval was recorded as approved and the waiting workflow step resumed.
    /// </summary>
    Approved = 1,

    /// <summary>
    /// The approval was recorded as rejected and the waiting workflow step was terminally failed
    /// as non-retryable.
    /// </summary>
    Rejected,

    /// <summary>
    /// The decision was ignored because the given step is no longer the production's currently
    /// pending approval - it was already decided by an earlier request, the execution was
    /// cancelled, or a newer approval superseded it. This is a clean no-op, not an error: duplicate
    /// decisions (a redelivered notification, or the same reviewer double-clicking) and a race
    /// against a concurrent cancellation both resolve to this outcome.
    /// </summary>
    NoLongerPending,
}
