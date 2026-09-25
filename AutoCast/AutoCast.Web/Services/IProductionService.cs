namespace AutoCast.Web.Services;

using AutoCast.Web.Models;

/// <summary>
/// Defines operations for managing the AutoCast production pipeline,
/// approval gates, channel configuration, and telemetry.
/// </summary>
public interface IProductionService
{
    /// <summary>Retrieves aggregate KPI metrics for the dashboard control deck.</summary>
    Task<DashboardMetrics> GetDashboardMetricsAsync(CancellationToken cancellationToken = default);

    /// <summary>Retrieves active YouTube channel summary and strategy configuration.</summary>
    Task<ChannelSummary> GetChannelSummaryAsync(CancellationToken cancellationToken = default);

    /// <summary>Retrieves productions with optional state filtering.</summary>
    Task<IReadOnlyList<ProductionItem>> GetProductionsAsync(ProductionState? filterState = null, CancellationToken cancellationToken = default);

    /// <summary>Retrieves a specific production item by its unique identifier.</summary>
    Task<ProductionItem?> GetProductionByIdAsync(Guid id, CancellationToken cancellationToken = default);

    /// <summary>Retrieves pending and recent approval requests.</summary>
    Task<IReadOnlyList<ApprovalRequest>> GetApprovalRequestsAsync(CancellationToken cancellationToken = default);

    /// <summary>Retrieves current status and connectivity of all integrated external providers.</summary>
    Task<IReadOnlyList<ProviderHealth>> GetProviderHealthAsync(CancellationToken cancellationToken = default);

    /// <summary>Approves a pending gate request and resumes pipeline progression.</summary>
    Task<bool> ApproveRequestAsync(Guid approvalId, string? notes = null, CancellationToken cancellationToken = default);

    /// <summary>Rejects a pending gate request with feedback and optionally requests regeneration.</summary>
    Task<bool> RejectRequestAsync(Guid approvalId, string reason, bool regenerate, CancellationToken cancellationToken = default);

    /// <summary>Retries a failed or paused workflow step for a given production.</summary>
    Task<bool> RetryProductionStepAsync(Guid productionId, CancellationToken cancellationToken = default);

    /// <summary>Cancels active execution for a given production.</summary>
    Task<bool> CancelProductionAsync(Guid productionId, CancellationToken cancellationToken = default);

    /// <summary>Initiates a new production from a topic and angle.</summary>
    Task<ProductionItem> TriggerNewProductionAsync(string topic, string angle, DateTime targetDate, CancellationToken cancellationToken = default);

    /// <summary>Toggles the channel operational approval mode between FullAuto and ReviewMode.</summary>
    Task<ApprovalMode> ToggleApprovalModeAsync(ApprovalMode newMode, CancellationToken cancellationToken = default);

    /// <summary>
    /// Loads the persisted workflow step history for a production's durable workflow execution
    /// directly from the workflow execution repository, reflecting durable state rather than
    /// in-memory/live state - so a page refresh or app restart shows the same information
    /// (EPIC-WF TASK-WF-09).
    /// </summary>
    /// <param name="productionId">The production whose workflow step history to load.</param>
    /// <param name="actorUserId">
    /// The identifier of the user requesting the history; must own the channel that owns the
    /// production.
    /// </param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// The step history ordered by key then attempt number, or an empty list when the production
    /// has no durable workflow execution.
    /// </returns>
    /// <exception cref="InvalidOperationException">The production does not exist.</exception>
    /// <exception cref="UnauthorizedAccessException">
    /// <paramref name="actorUserId"/> does not own the channel that owns the production.
    /// </exception>
    Task<IReadOnlyList<WorkflowStepModel>> GetWorkflowStepHistoryAsync(
        Guid productionId,
        string actorUserId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Retries a failed, retryable persisted workflow step via <c>IWorkflowStepRetryCommand</c>
    /// (EPIC-WF TASK-WF-07). Never throws for expected rejection paths (unauthorized, not
    /// retryable, or already retried by a concurrent/duplicate request); those are reported
    /// through the returned result's <see cref="WorkflowStepActionResult.Message"/> so the caller
    /// can surface a MudBlazor snackbar/alert without a try/catch.
    /// </summary>
    /// <param name="productionId">The production that owns the failed step.</param>
    /// <param name="workflowExecutionId">The workflow execution that owns the failed step.</param>
    /// <param name="stepId">The failed workflow-step attempt to retry.</param>
    /// <param name="actorUserId">The identifier of the user requesting the retry.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    Task<WorkflowStepActionResult> RetryWorkflowStepAsync(
        Guid productionId,
        Guid workflowExecutionId,
        Guid stepId,
        string actorUserId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Records an approval or rejection decision for a persisted workflow step waiting on
    /// approval via <c>IApprovalGateService</c> (EPIC-WF TASK-WF-08). Never throws for expected
    /// rejection paths (unauthorized, or the step already decided/superseded); those are reported
    /// through the returned result's <see cref="WorkflowStepActionResult.Message"/>.
    /// </summary>
    /// <param name="workflowExecutionId">The workflow execution that owns the waiting step.</param>
    /// <param name="stepId">The waiting step the decision applies to.</param>
    /// <param name="approved"><see langword="true"/> to approve; <see langword="false"/> to reject.</param>
    /// <param name="actorUserId">The identifier of the reviewing user.</param>
    /// <param name="reason">An optional human-readable reason, primarily useful for rejections.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    Task<WorkflowStepActionResult> DecideWorkflowApprovalAsync(
        Guid workflowExecutionId,
        Guid stepId,
        bool approved,
        string actorUserId,
        string? reason = null,
        CancellationToken cancellationToken = default);
}
