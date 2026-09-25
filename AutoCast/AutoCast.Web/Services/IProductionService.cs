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
}
