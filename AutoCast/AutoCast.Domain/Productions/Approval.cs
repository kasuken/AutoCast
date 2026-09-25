using AutoCast.Domain.Common;
using AutoCast.Domain.Enums;

namespace AutoCast.Domain.Productions;

public sealed class Approval
{
    private Approval()
    {
        RequestedByUserId = null!;
    }

    internal Approval(
        Guid productionId,
        ApprovalGate gate,
        int artifactVersion,
        string requestedByUserId,
        DateTimeOffset requestedAtUtc)
    {
        Id = Guid.NewGuid();
        ProductionId = productionId;
        if (!Enum.IsDefined(gate))
        {
            throw new ArgumentOutOfRangeException(nameof(gate));
        }

        Gate = gate;
        ArtifactVersion = DomainGuard.Positive(artifactVersion, nameof(artifactVersion));
        RequestedByUserId = DomainGuard.RequiredText(requestedByUserId, nameof(requestedByUserId), 450);
        RequestedAtUtc = DomainGuard.Utc(requestedAtUtc, nameof(requestedAtUtc));
        Decision = ApprovalDecision.Pending;
    }

    public Guid Id { get; private set; }
    public Guid ProductionId { get; private set; }
    public ApprovalGate Gate { get; private set; }
    public int ArtifactVersion { get; private set; }
    public ApprovalDecision Decision { get; private set; }
    public string RequestedByUserId { get; private set; }
    public string? DecidedByUserId { get; private set; }
    public string? Reason { get; private set; }
    public DateTimeOffset RequestedAtUtc { get; private set; }
    public DateTimeOffset? DecidedAtUtc { get; private set; }

    internal void Approve(string actorUserId, string? reason, DateTimeOffset decidedAtUtc)
    {
        Decide(ApprovalDecision.Approved, actorUserId, reason, decidedAtUtc);
    }

    internal void Reject(string actorUserId, string reason, DateTimeOffset decidedAtUtc)
    {
        Decide(ApprovalDecision.Rejected, actorUserId, reason, decidedAtUtc);
    }

    internal void Invalidate(string reason, DateTimeOffset invalidatedAtUtc, string actorUserId)
    {
        if (Decision is ApprovalDecision.Invalidated)
        {
            return;
        }

        if (Decision is ApprovalDecision.Approved or ApprovalDecision.Rejected or ApprovalDecision.Pending)
        {
            var timestamp = DomainGuard.Utc(invalidatedAtUtc, nameof(invalidatedAtUtc));
            if (timestamp < RequestedAtUtc || (DecidedAtUtc is { } decidedAt && timestamp < decidedAt))
            {
                throw new ArgumentException("The invalidation timestamp cannot precede the approval history.", nameof(invalidatedAtUtc));
            }

            var invalidationReason = DomainGuard.RequiredText(reason, nameof(reason), 2048);
            var actor = DomainGuard.RequiredText(actorUserId, nameof(actorUserId), 450);
            Decision = ApprovalDecision.Invalidated;
            Reason = invalidationReason;
            DecidedByUserId = actor;
            DecidedAtUtc = timestamp;
        }
    }

    private void Decide(ApprovalDecision decision, string actorUserId, string? reason, DateTimeOffset decidedAtUtc)
    {
        if (Decision != ApprovalDecision.Pending)
        {
            throw new DomainRuleViolationException("Only pending approvals can be decided.");
        }

        var timestamp = DomainGuard.Utc(decidedAtUtc, nameof(decidedAtUtc));
        if (timestamp < RequestedAtUtc)
        {
            throw new ArgumentException("The decision timestamp cannot precede the approval request.", nameof(decidedAtUtc));
        }

        var actor = DomainGuard.RequiredText(actorUserId, nameof(actorUserId), 450);
        var decisionReason = DomainGuard.OptionalText(reason, nameof(reason), 2048);
        Decision = decision;
        DecidedByUserId = actor;
        Reason = decisionReason;
        DecidedAtUtc = timestamp;
    }
}
