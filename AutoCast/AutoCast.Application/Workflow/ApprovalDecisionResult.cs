using AutoCast.Domain.Productions;

namespace AutoCast.Application.Workflow;

/// <summary>
/// The result of recording an approval decision via <see cref="IApprovalGateService.RecordDecisionAsync"/>.
/// </summary>
/// <param name="Outcome">What happened as a result of recording the decision.</param>
/// <param name="Step">
/// The affected workflow step, or <see langword="null"/> when <paramref name="Outcome"/> is
/// <see cref="ApprovalDecisionOutcome.NoLongerPending"/> (there is nothing new to report on).
/// </param>
public sealed record ApprovalDecisionResult(ApprovalDecisionOutcome Outcome, WorkflowStep? Step);
