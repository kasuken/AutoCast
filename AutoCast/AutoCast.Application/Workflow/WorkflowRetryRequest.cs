using AutoCast.Domain.Common;

namespace AutoCast.Application.Workflow;

/// <summary>
/// The data needed to start and redispatch the next attempt of a previously failed, retryable
/// workflow step once its scheduled backoff delay has elapsed (EPIC-WF TASK-WF-05; see
/// docs/DEVELOPMENT.md "Workflow runtime" and GitHub issue #28, DISC-08).
/// </summary>
/// <remarks>
/// This is intentionally a plain, simply-serializable record (only <see cref="Guid"/>, nullable
/// <see cref="Guid"/>, and <see cref="string"/> members) because <see cref="IWorkflowRetryScheduler"/>
/// implementations may persist it (e.g. as Hangfire job arguments) to survive an application
/// restart across the backoff delay.
/// </remarks>
public sealed record WorkflowRetryRequest
{
    private WorkflowRetryRequest(Guid productionId, Guid workflowExecutionId, string stepKey, Guid? inputAssetId)
    {
        ProductionId = productionId;
        WorkflowExecutionId = workflowExecutionId;
        StepKey = stepKey;
        InputAssetId = inputAssetId;
    }

    /// <summary>The identifier of the production that owns the failed workflow step.</summary>
    public Guid ProductionId { get; }

    /// <summary>The identifier of the workflow execution the failed step belongs to.</summary>
    public Guid WorkflowExecutionId { get; }

    /// <summary>The stable key identifying which stage the failed step represents.</summary>
    public string StepKey { get; }

    /// <summary>The optional production-owned input asset the retried attempt should reuse.</summary>
    public Guid? InputAssetId { get; }

    /// <summary>
    /// Creates a validated <see cref="WorkflowRetryRequest"/>.
    /// </summary>
    /// <param name="productionId">The owning production; must not be <see cref="Guid.Empty"/>.</param>
    /// <param name="workflowExecutionId">The workflow execution; must not be <see cref="Guid.Empty"/>.</param>
    /// <param name="stepKey">The stage key; required, non-blank, max 128 characters.</param>
    /// <param name="inputAssetId">An optional production-owned input asset to reuse for the retry.</param>
    /// <returns>A new <see cref="WorkflowRetryRequest"/>.</returns>
    public static WorkflowRetryRequest Create(
        Guid productionId,
        Guid workflowExecutionId,
        string stepKey,
        Guid? inputAssetId)
    {
        if (productionId == Guid.Empty)
        {
            throw new ArgumentException("The production identifier is required.", nameof(productionId));
        }

        if (workflowExecutionId == Guid.Empty)
        {
            throw new ArgumentException("The workflow execution identifier is required.", nameof(workflowExecutionId));
        }

        return new WorkflowRetryRequest(
            productionId,
            workflowExecutionId,
            DomainGuard.RequiredText(stepKey, nameof(stepKey), 128),
            inputAssetId);
    }
}
