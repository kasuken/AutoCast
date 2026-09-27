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

    /// <summary>
    /// Loads every production of <paramref name="actorUserId"/>'s own channel that is currently
    /// paused waiting for a human decision (TASK-APPROVAL-04), reading the real, persisted
    /// <c>Production</c> aggregate rather than sample/prototype data - the real counterpart to
    /// <see cref="GetApprovalRequestsAsync"/> that backs the Approval Queue page. Each entry carries
    /// the gate, the artifact version under review, why the gate is pausing the production, and
    /// gate-relevant review context (script review findings for the Script gate, video validation
    /// findings for the Video gate). Never throws for an unrecognized or unowned user: since this
    /// reads only the caller's own channel (never another user's), there is nothing to authorize
    /// against beyond resolving that channel, so it simply returns an empty list when
    /// <paramref name="actorUserId"/> owns no channel yet.
    /// </summary>
    /// <param name="actorUserId">The identifier of the user whose own channel to scope the queue to.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The paused productions' approvals, oldest request first, or an empty list when none are pending.</returns>
    Task<IReadOnlyList<PendingApprovalModel>> GetPendingApprovalsAsync(
        string actorUserId, CancellationToken cancellationToken = default);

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
    /// <param name="isRegenerationRequest">
    /// <see langword="true"/> when a rejection is a "request regeneration" rather than an outright
    /// kill (TASK-APPROVAL-02) - the reason is stored tagged so it can be told apart later; see
    /// <see cref="AutoCast.Application.Workflow.RegenerationRequest"/>. Ignored when
    /// <paramref name="approved"/> is <see langword="true"/>.
    /// </param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    Task<WorkflowStepActionResult> DecideWorkflowApprovalAsync(
        Guid workflowExecutionId,
        Guid stepId,
        bool approved,
        string actorUserId,
        string? reason = null,
        CancellationToken cancellationToken = default,
        bool isRegenerationRequest = false);

    /// <summary>
    /// Loads every persisted research document version for a production, most recent first
    /// (TASK-CONTENT-03), including each source, each claim's source-provenance links, and
    /// counterarguments - reflecting durable state, not sample data.
    /// </summary>
    /// <param name="productionId">The production whose research to load.</param>
    /// <param name="actorUserId">The identifier of the user requesting the research; must own the channel that owns the production.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The research documents, or an empty list when none exist yet.</returns>
    /// <exception cref="InvalidOperationException">The production does not exist.</exception>
    /// <exception cref="UnauthorizedAccessException"><paramref name="actorUserId"/> does not own the channel that owns the production.</exception>
    Task<IReadOnlyList<ResearchDocumentModel>> GetResearchDocumentsAsync(
        Guid productionId,
        string actorUserId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Loads every persisted script version for a production, most recent first
    /// (TASK-CONTENT-06), including each version's sections and recorded reviews with their
    /// findings - reflecting durable state, not sample data.
    /// </summary>
    /// <param name="productionId">The production whose script versions to load.</param>
    /// <param name="actorUserId">The identifier of the user requesting the scripts; must own the channel that owns the production.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The script versions, or an empty list when none exist yet.</returns>
    /// <exception cref="InvalidOperationException">The production does not exist.</exception>
    /// <exception cref="UnauthorizedAccessException"><paramref name="actorUserId"/> does not own the channel that owns the production.</exception>
    Task<IReadOnlyList<ScriptVersionModel>> GetScriptVersionsAsync(
        Guid productionId,
        string actorUserId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Creates a new, additive script version by hand from edited content (TASK-CONTENT-06),
    /// exactly as <c>GenerateScriptJob</c> would from a provider call - never overwriting or
    /// removing a prior version. Never throws for expected rejection paths (unauthorized, no
    /// production found, or invalid content); those are reported through the returned result's
    /// <see cref="ScriptRevisionResult.Message"/>.
    /// </summary>
    /// <param name="productionId">The production to add the new script version to.</param>
    /// <param name="actorUserId">The identifier of the editing user; must own the channel that owns the production.</param>
    /// <param name="edit">The edited script content.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    Task<ScriptRevisionResult> CreateScriptRevisionAsync(
        Guid productionId,
        string actorUserId,
        ScriptEditModel edit,
        CancellationToken cancellationToken = default);
}
