using AutoCast.Domain.Common;
using AutoCast.Domain.Enums;

namespace AutoCast.Domain.Productions;

/// <summary>
/// Immutable audit data for one production lifecycle state change.
/// </summary>
public sealed class ProductionStateTransition
{
    private ProductionStateTransition()
    {
    }

    internal ProductionStateTransition(
        Guid productionId,
        ProductionState fromState,
        ProductionState toState,
        ProductionState lastSuccessfulState,
        ProductionStateTransitionKind kind,
        Guid originatingWorkflowStepId,
        Guid? relatedWorkflowStepId,
        Guid? approvalId,
        string? reason,
        bool retryable,
        DateTimeOffset changedAtUtc,
        long aggregateVersion)
    {
        if (productionId == Guid.Empty || originatingWorkflowStepId == Guid.Empty)
        {
            throw new ArgumentException("A state transition requires a production and originating workflow step.");
        }

        if (!Enum.IsDefined(fromState) ||
            !Enum.IsDefined(toState) ||
            !Enum.IsDefined(lastSuccessfulState) ||
            !Enum.IsDefined(kind))
        {
            throw new ArgumentOutOfRangeException(nameof(kind), "A state transition contains an unknown enum value.");
        }

        if (fromState == toState)
        {
            throw new ArgumentException("A state transition must change the production state.", nameof(toState));
        }

        if (relatedWorkflowStepId == Guid.Empty || approvalId == Guid.Empty)
        {
            throw new ArgumentException("Optional state transition references must be non-empty identifiers.");
        }

        var normalizedReason = DomainGuard.OptionalText(reason, nameof(reason), 2048);
        if ((kind is ProductionStateTransitionKind.Failed or
                 ProductionStateTransitionKind.Cancelled or
                 ProductionStateTransitionKind.ApprovalRejected) &&
            normalizedReason is null)
        {
            throw new ArgumentException("Failure and cancellation transitions require a reason.", nameof(reason));
        }

        if (kind != ProductionStateTransitionKind.Failed && retryable)
        {
            throw new ArgumentException("Only failure transitions can be marked retryable.", nameof(retryable));
        }

        var requiresApproval = kind is ProductionStateTransitionKind.ApprovalPaused or
            ProductionStateTransitionKind.ApprovalResumed or
            ProductionStateTransitionKind.ApprovalRejected;
        if (requiresApproval != approvalId.HasValue)
        {
            throw new ArgumentException("Approval transitions must reference their approval.", nameof(approvalId));
        }

        if ((kind == ProductionStateTransitionKind.Retried) != relatedWorkflowStepId.HasValue)
        {
            throw new ArgumentException("Retry transitions must reference the previous failed step.", nameof(relatedWorkflowStepId));
        }

        Id = Guid.NewGuid();
        ProductionId = productionId;
        FromState = fromState;
        ToState = toState;
        LastSuccessfulState = lastSuccessfulState;
        Kind = kind;
        OriginatingWorkflowStepId = originatingWorkflowStepId;
        RelatedWorkflowStepId = relatedWorkflowStepId;
        ApprovalId = approvalId;
        Reason = normalizedReason;
        Retryable = retryable;
        ChangedAtUtc = DomainGuard.Utc(changedAtUtc, nameof(changedAtUtc));
        AggregateVersion = DomainGuard.Positive(aggregateVersion, nameof(aggregateVersion));
    }

    /// <summary>Gets the transition identifier.</summary>
    public Guid Id { get; private set; }

    /// <summary>Gets the owning production identifier.</summary>
    public Guid ProductionId { get; private set; }

    /// <summary>Gets the state before the transition.</summary>
    public ProductionState FromState { get; private set; }

    /// <summary>Gets the state after the transition.</summary>
    public ProductionState ToState { get; private set; }

    /// <summary>Gets the latest successful state retained by the production.</summary>
    public ProductionState LastSuccessfulState { get; private set; }

    /// <summary>Gets the reason category for this transition.</summary>
    public ProductionStateTransitionKind Kind { get; private set; }

    /// <summary>Gets the workflow step that originated the transition.</summary>
    public Guid OriginatingWorkflowStepId { get; private set; }

    /// <summary>Gets the previous failed attempt for a retry transition.</summary>
    public Guid? RelatedWorkflowStepId { get; private set; }

    /// <summary>Gets the approval associated with an approval pause or resume.</summary>
    public Guid? ApprovalId { get; private set; }

    /// <summary>Gets the safe failure or cancellation summary, when applicable.</summary>
    public string? Reason { get; private set; }

    /// <summary>Gets whether a failure transition permits retry.</summary>
    public bool Retryable { get; private set; }

    /// <summary>Gets the UTC timestamp of the transition.</summary>
    public DateTimeOffset ChangedAtUtc { get; private set; }

    /// <summary>Gets the aggregate version produced by the transition.</summary>
    public long AggregateVersion { get; private set; }
}
