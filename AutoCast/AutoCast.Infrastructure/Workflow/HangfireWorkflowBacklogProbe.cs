using AutoCast.Application.Workflow.Diagnostics;
using Hangfire;
using Microsoft.Extensions.Logging;

namespace AutoCast.Infrastructure.Workflow;

/// <summary>
/// The <see cref="IWorkflowBacklogProbe"/> implementation backed by Hangfire's own monitoring API
/// (TASK-OBS-05; GitHub issue #138) - the workflow-step dispatch backlog counter this codebase
/// already has, since every workflow-step dispatch and scheduled retry already flows through
/// Hangfire (<c>AddAutoCastHangfire</c>, <c>HangfireWorkflowRetryScheduler</c>). This deliberately
/// avoids introducing a second, parallel counter.
/// </summary>
public sealed class HangfireWorkflowBacklogProbe(ILogger<HangfireWorkflowBacklogProbe> logger) : IWorkflowBacklogProbe
{
    private readonly ILogger<HangfireWorkflowBacklogProbe> _logger =
        logger ?? throw new ArgumentNullException(nameof(logger));

    /// <inheritdoc />
    public int GetPendingWorkflowStepCount()
    {
        try
        {
            var statistics = JobStorage.Current.GetMonitoringApi().GetStatistics();
            var pending = statistics.Enqueued + statistics.Scheduled + statistics.Processing;
            return pending > int.MaxValue ? int.MaxValue : (int)pending;
        }
        catch (Exception ex)
        {
            // Best-effort: an unreachable/misconfigured job storage must never fail the whole
            // detection cycle over this one, non-critical signal (AGENTS.md's assumption that
            // external/infrastructure dependencies will sometimes fail applies here too).
            _logger.LogWarning(ex, "Could not read the Hangfire monitoring statistics for the workflow-step dispatch backlog.");
            return 0;
        }
    }
}
