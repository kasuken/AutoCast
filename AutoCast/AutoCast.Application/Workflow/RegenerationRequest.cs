namespace AutoCast.Application.Workflow;

/// <summary>
/// "Request regeneration" (TASK-APPROVAL-02) is not a distinct domain decision - the closed
/// <see cref="AutoCast.Domain.Enums.ApprovalDecision"/> enum models only
/// <c>Pending</c>/<c>Approved</c>/<c>Rejected</c>/<c>Invalidated</c>, and the domain does not
/// otherwise track "send back for revision" as its own concept (<see cref="Approval"/> has no such
/// flag). It is instead a rejection whose stored reason is tagged with <see cref="ReasonPrefix"/>,
/// so a reviewer who wants a fresh script/video/metadata pass rather than an outright kill can be
/// told apart later - in the audit trail, in a UI list of past decisions, or by a future job that
/// might act on it - from a rejection with no such intent, while reusing exactly the same terminal,
/// non-retryable rejection path <see cref="IApprovalGateService.RecordDecisionAsync"/> already
/// implements (<c>Production.DecideApproval</c> + <c>Production.FailWorkflowStepAfterApprovalRejection</c>).
/// </summary>
public static class RegenerationRequest
{
    /// <summary>The fixed prefix that marks a rejection's <see cref="Domain.Productions.Approval.Reason"/> as a regeneration request.</summary>
    public const string ReasonPrefix = "Regeneration requested: ";

    /// <summary>
    /// Formats a reviewer-supplied reason (if any) as a regeneration request.
    /// </summary>
    public static string FormatReason(string? reviewerReason) =>
        string.IsNullOrWhiteSpace(reviewerReason)
            ? ReasonPrefix.TrimEnd()
            : ReasonPrefix + reviewerReason.Trim();

    /// <summary>
    /// Returns <see langword="true"/> when a stored decision reason marks a regeneration request.
    /// </summary>
    public static bool IsRegenerationReason(string? decisionReason) =>
        decisionReason is not null && decisionReason.StartsWith(ReasonPrefix, StringComparison.Ordinal);
}
