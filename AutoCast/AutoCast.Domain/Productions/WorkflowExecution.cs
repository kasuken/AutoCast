using AutoCast.Domain.Common;
using AutoCast.Domain.Enums;

namespace AutoCast.Domain.Productions;

public sealed class WorkflowExecution
{
    private WorkflowExecution()
    {
    }

    internal WorkflowExecution(Guid productionId, DateTimeOffset createdAtUtc)
    {
        Id = Guid.NewGuid();
        ProductionId = productionId;
        CreatedAtUtc = DomainGuard.Utc(createdAtUtc, nameof(createdAtUtc));
        UpdatedAtUtc = CreatedAtUtc;
        Version = 1;
        Status = WorkflowExecutionStatus.Created;
    }

    public Guid Id { get; private set; }
    public Guid ProductionId { get; private set; }
    public WorkflowExecutionStatus Status { get; private set; }
    public DateTimeOffset CreatedAtUtc { get; private set; }
    public DateTimeOffset UpdatedAtUtc { get; private set; }
    public DateTimeOffset? StartedAtUtc { get; private set; }
    public DateTimeOffset? CompletedAtUtc { get; private set; }
    public string? FailureReason { get; private set; }
    public long Version { get; private set; }

    private List<WorkflowStep> StepEntries { get; set; } = [];

    public IReadOnlyCollection<WorkflowStep> Steps => StepEntries.AsReadOnly();

    internal WorkflowStep StartStep(string key, DateTimeOffset startedAtUtc, Guid? inputAssetId)
    {
        var timestamp = DomainGuard.Utc(startedAtUtc, nameof(startedAtUtc));
        if (Status is WorkflowExecutionStatus.Completed or WorkflowExecutionStatus.Cancelled)
        {
            throw new DomainRuleViolationException("A completed or cancelled workflow execution cannot start a step.");
        }

        var stepKey = DomainGuard.RequiredText(key, nameof(key), 128);
        var lastAttempt = StepEntries
            .Where(step => step.Key == stepKey)
            .OrderByDescending(step => step.AttemptNumber)
            .FirstOrDefault();
        if (lastAttempt is { Status: WorkflowStepStatus.Running or WorkflowStepStatus.Succeeded or WorkflowStepStatus.WaitingForApproval })
        {
            throw new DomainRuleViolationException("The workflow step is already active or has completed successfully.");
        }

        if (lastAttempt is { Status: WorkflowStepStatus.Failed, Retryable: false })
        {
            throw new DomainRuleViolationException("The failed workflow step is not retryable.");
        }

        var attemptNumber = (lastAttempt?.AttemptNumber ?? 0) + 1;
        var step = new WorkflowStep(ProductionId, Id, stepKey, attemptNumber, timestamp);
        step.Start(timestamp, inputAssetId);
        StepEntries.Add(step);
        StartedAtUtc ??= timestamp;
        Status = WorkflowExecutionStatus.Running;
        FailureReason = null;
        Touch(timestamp);
        return step;
    }

    internal void WaitForApproval(WorkflowStep step, DateTimeOffset changedAtUtc)
    {
        EnsureOwned(step);
        step.WaitForApproval(changedAtUtc);
        Status = WorkflowExecutionStatus.WaitingForApproval;
        Touch(changedAtUtc);
    }

    internal void ResumeAfterApproval(WorkflowStep step, DateTimeOffset resumedAtUtc)
    {
        EnsureOwned(step);
        if (Status != WorkflowExecutionStatus.WaitingForApproval)
        {
            throw new DomainRuleViolationException("Only a workflow waiting for approval can resume.");
        }

        step.ResumeAfterApproval(resumedAtUtc);
        Status = WorkflowExecutionStatus.Running;
        Touch(resumedAtUtc);
    }

    internal void CompleteStep(WorkflowStep step, Guid? outputAssetId, DateTimeOffset changedAtUtc)
    {
        EnsureOwned(step);
        step.Complete(changedAtUtc, outputAssetId);
        var latestAttempts = StepEntries
            .GroupBy(candidate => candidate.Key)
            .Select(attempts => attempts.MaxBy(candidate => candidate.AttemptNumber)!);
        if (latestAttempts.All(candidate => candidate.Status == WorkflowStepStatus.Succeeded))
        {
            Status = WorkflowExecutionStatus.Completed;
            CompletedAtUtc = DomainGuard.Utc(changedAtUtc, nameof(changedAtUtc));
        }
        else
        {
            Status = WorkflowExecutionStatus.Running;
        }

        Touch(changedAtUtc);
    }

    internal void FailStep(WorkflowStep step, string reason, bool retryable, DateTimeOffset changedAtUtc)
    {
        EnsureOwned(step);
        step.Fail(reason, retryable, changedAtUtc);
        Status = WorkflowExecutionStatus.Failed;
        FailureReason = DomainGuard.RequiredText(reason, nameof(reason), 2048);
        Touch(changedAtUtc);
    }

    internal void FailStepAfterApprovalRejection(WorkflowStep step, string reason, DateTimeOffset changedAtUtc)
    {
        EnsureOwned(step);
        if (Status != WorkflowExecutionStatus.WaitingForApproval)
        {
            throw new DomainRuleViolationException("Only a workflow waiting for approval can fail from a rejected approval.");
        }

        step.FailWhileWaitingForApproval(reason, changedAtUtc);
        Status = WorkflowExecutionStatus.Failed;
        FailureReason = DomainGuard.RequiredText(reason, nameof(reason), 2048);
        Touch(changedAtUtc);
    }

    internal void Cancel(DateTimeOffset cancelledAtUtc)
    {
        if (Status is WorkflowExecutionStatus.Completed or WorkflowExecutionStatus.Cancelled)
        {
            throw new DomainRuleViolationException("A completed or cancelled workflow execution cannot be cancelled.");
        }

        var timestamp = DomainGuard.Utc(cancelledAtUtc, nameof(cancelledAtUtc));
        foreach (var step in StepEntries.Where(candidate =>
                     candidate.Status is WorkflowStepStatus.Pending or
                         WorkflowStepStatus.Running or
                         WorkflowStepStatus.WaitingForApproval))
        {
            step.Cancel(timestamp);
        }

        CompletedAtUtc = timestamp;
        Status = WorkflowExecutionStatus.Cancelled;
        Touch(timestamp);
    }

    internal WorkflowStep GetStep(Guid stepId) =>
        StepEntries.SingleOrDefault(step => step.Id == stepId)
        ?? throw new DomainRuleViolationException("The workflow step does not belong to this execution.");

    private void EnsureOwned(WorkflowStep step)
    {
        ArgumentNullException.ThrowIfNull(step);
        if (step.WorkflowExecutionId != Id || StepEntries.All(candidate => candidate.Id != step.Id))
        {
            throw new DomainRuleViolationException("The workflow step does not belong to this execution.");
        }
    }

    private void Touch(DateTimeOffset updatedAtUtc)
    {
        var timestamp = DomainGuard.Utc(updatedAtUtc, nameof(updatedAtUtc));
        if (timestamp < UpdatedAtUtc)
        {
            throw new ArgumentException("The update timestamp cannot precede the previous update.", nameof(updatedAtUtc));
        }

        UpdatedAtUtc = timestamp;
        Version = checked(Version + 1);
    }
}
