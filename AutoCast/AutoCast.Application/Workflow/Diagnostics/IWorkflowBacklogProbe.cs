namespace AutoCast.Application.Workflow.Diagnostics;

/// <summary>
/// Reports the current workflow-step dispatch backlog (enqueued, scheduled, and processing jobs) for
/// <see cref="IProductionHealthDetector"/>'s queue/backlog-growth signal (TASK-OBS-05; GitHub issue
/// #138).
/// </summary>
/// <remarks>
/// This deliberately surfaces an existing counter rather than inventing a new one: Hangfire (already
/// the durable job scheduler this workflow runtime is built on - see AGENTS.md, DISC-08) already
/// tracks these counts in its own storage for its dashboard, so <c>HangfireWorkflowBacklogProbe</c>
/// (<c>AutoCast.Infrastructure</c>) reads them from <c>JobStorage.Current.GetMonitoringApi()</c>
/// instead of maintaining a second, parallel count.
/// </remarks>
public interface IWorkflowBacklogProbe
{
    /// <summary>
    /// Returns the current count of pending (enqueued, scheduled, or currently processing)
    /// workflow-step dispatch jobs, or <c>0</c> if the count could not be determined (a non-fatal
    /// condition for this best-effort signal - see the implementation's own remarks).
    /// </summary>
    int GetPendingWorkflowStepCount();
}
