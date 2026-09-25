using AutoCast.Domain.Common;
using AutoCast.Domain.Enums;

namespace AutoCast.Domain.Productions;

public sealed class WorkflowStep
{
    private WorkflowStep()
    {
        Key = null!;
    }

    internal WorkflowStep(
        Guid productionId,
        Guid workflowExecutionId,
        string key,
        int attemptNumber,
        DateTimeOffset createdAtUtc)
    {
        Id = Guid.NewGuid();
        ProductionId = productionId;
        WorkflowExecutionId = workflowExecutionId;
        Key = DomainGuard.RequiredText(key, nameof(key), 128);
        AttemptNumber = DomainGuard.Positive(attemptNumber, nameof(attemptNumber));
        CreatedAtUtc = DomainGuard.Utc(createdAtUtc, nameof(createdAtUtc));
        Status = WorkflowStepStatus.Pending;
    }

    public Guid Id { get; private set; }
    public Guid ProductionId { get; private set; }
    public Guid WorkflowExecutionId { get; private set; }
    public string Key { get; private set; }
    public int AttemptNumber { get; private set; }
    public WorkflowStepStatus Status { get; private set; }
    public DateTimeOffset CreatedAtUtc { get; private set; }
    public DateTimeOffset? StartedAtUtc { get; private set; }
    public DateTimeOffset? CompletedAtUtc { get; private set; }
    public Guid? InputAssetId { get; private set; }
    public Guid? OutputAssetId { get; private set; }
    public string? FailureReason { get; private set; }
    public bool Retryable { get; private set; }

    internal void Start(DateTimeOffset startedAtUtc, Guid? inputAssetId)
    {
        if (Status != WorkflowStepStatus.Pending)
        {
            throw new DomainRuleViolationException("Only a pending workflow step can start.");
        }

        var startedAt = DomainGuard.Utc(startedAtUtc, nameof(startedAtUtc));
        if (startedAt < CreatedAtUtc)
        {
            throw new ArgumentException("The step start timestamp cannot precede its creation.", nameof(startedAtUtc));
        }

        StartedAtUtc = startedAt;
        InputAssetId = inputAssetId;
        Status = WorkflowStepStatus.Running;
    }

    internal void Complete(DateTimeOffset completedAtUtc, Guid? outputAssetId)
    {
        if (Status != WorkflowStepStatus.Running)
        {
            throw new DomainRuleViolationException("Only a running workflow step can complete.");
        }

        var completedAt = DomainGuard.Utc(completedAtUtc, nameof(completedAtUtc));
        if (completedAt < StartedAtUtc)
        {
            throw new ArgumentException("The step completion timestamp cannot precede its start.", nameof(completedAtUtc));
        }

        CompletedAtUtc = completedAt;
        OutputAssetId = outputAssetId;
        FailureReason = null;
        Retryable = false;
        Status = WorkflowStepStatus.Succeeded;
    }

    internal void Fail(string reason, bool retryable, DateTimeOffset failedAtUtc)
    {
        if (Status != WorkflowStepStatus.Running)
        {
            throw new DomainRuleViolationException("Only a running workflow step can fail.");
        }

        var failedAt = DomainGuard.Utc(failedAtUtc, nameof(failedAtUtc));
        if (failedAt < StartedAtUtc)
        {
            throw new ArgumentException("The step failure timestamp cannot precede its start.", nameof(failedAtUtc));
        }

        CompletedAtUtc = failedAt;
        FailureReason = DomainGuard.RequiredText(reason, nameof(reason), 2048);
        Retryable = retryable;
        Status = WorkflowStepStatus.Failed;
    }

    internal void WaitForApproval(DateTimeOffset waitingAtUtc)
    {
        if (Status != WorkflowStepStatus.Running)
        {
            throw new DomainRuleViolationException("Only a running workflow step can wait for approval.");
        }

        var waitingAt = DomainGuard.Utc(waitingAtUtc, nameof(waitingAtUtc));
        if (waitingAt < StartedAtUtc)
        {
            throw new ArgumentException("The wait timestamp cannot precede the step start.", nameof(waitingAtUtc));
        }

        CompletedAtUtc = waitingAt;
        Status = WorkflowStepStatus.WaitingForApproval;
    }

    internal void ResumeAfterApproval(DateTimeOffset resumedAtUtc)
    {
        if (Status != WorkflowStepStatus.WaitingForApproval)
        {
            throw new DomainRuleViolationException("Only a workflow step waiting for approval can resume.");
        }

        var resumedAt = DomainGuard.Utc(resumedAtUtc, nameof(resumedAtUtc));
        if (CompletedAtUtc is not { } waitingAt || resumedAt < waitingAt)
        {
            throw new ArgumentException("The resume timestamp cannot precede the approval wait.", nameof(resumedAtUtc));
        }

        CompletedAtUtc = null;
        Status = WorkflowStepStatus.Running;
    }

    internal void FailWhileWaitingForApproval(string reason, DateTimeOffset failedAtUtc)
    {
        if (Status != WorkflowStepStatus.WaitingForApproval)
        {
            throw new DomainRuleViolationException("Only a workflow step waiting for approval can fail from a rejected approval.");
        }

        var failedAt = DomainGuard.Utc(failedAtUtc, nameof(failedAtUtc));
        if (CompletedAtUtc is not { } waitingAt || failedAt < waitingAt)
        {
            throw new ArgumentException("The rejection timestamp cannot precede the approval wait.", nameof(failedAtUtc));
        }

        CompletedAtUtc = failedAt;
        FailureReason = DomainGuard.RequiredText(reason, nameof(reason), 2048);
        Retryable = false;
        Status = WorkflowStepStatus.Failed;
    }

    internal void Cancel(DateTimeOffset cancelledAtUtc)
    {
        if (Status is WorkflowStepStatus.Succeeded or WorkflowStepStatus.Cancelled)
        {
            throw new DomainRuleViolationException("A completed or cancelled workflow step cannot be cancelled.");
        }

        var cancelledAt = DomainGuard.Utc(cancelledAtUtc, nameof(cancelledAtUtc));
        if (StartedAtUtc is { } startedAt && cancelledAt < startedAt)
        {
            throw new ArgumentException("The cancellation timestamp cannot precede the step start.", nameof(cancelledAtUtc));
        }

        CompletedAtUtc = cancelledAt;
        Status = WorkflowStepStatus.Cancelled;
        Retryable = false;
    }
}
