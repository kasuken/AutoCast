namespace AutoCast.Application.Workflow.Diagnostics;

/// <summary>
/// Configurable thresholds for <see cref="IProductionHealthDetector"/> (TASK-OBS-05; GitHub issue
/// #138). Bound from the <see cref="SectionName"/> configuration section, so an operator can tune
/// these from test-channel observations without a code change, mirroring
/// <c>AutoCast.Application.Storage.RetentionOptions</c>'s configuration-not-inline-constant approach.
/// </summary>
public sealed class ProductionHealthMonitorOptions
{
    /// <summary>The configuration section this options type binds from.</summary>
    public const string SectionName = "ProductionHealthMonitor";

    /// <summary>
    /// How long a <c>WorkflowStep</c> may stay <c>Running</c> before it is considered stuck. Defaults
    /// to 30 minutes - long enough to tolerate a slow provider call under this codebase's per-call
    /// timeouts, short enough to surface a genuinely hung step within an operator's working day.
    /// </summary>
    public TimeSpan StuckRunningStepThreshold { get; set; } = TimeSpan.FromMinutes(30);

    /// <summary>
    /// How long a <c>WorkflowStep</c> may stay <c>WaitingForApproval</c> before it is considered
    /// stuck. Defaults to 24 hours, since a human approval is expected to take much longer than an
    /// automated provider call - this only flags an approval nobody has looked at in a full day.
    /// </summary>
    public TimeSpan StuckWaitingForApprovalThreshold { get; set; } = TimeSpan.FromHours(24);

    /// <summary>
    /// The grace period past a <c>CalendarSlot</c>'s <c>ScheduledAtUtc</c> before a still-<c>Planned</c>
    /// slot is considered to have missed cadence. Defaults to 1 hour, tolerating ordinary scheduling
    /// jitter without flagging every slot the instant its scheduled time passes.
    /// </summary>
    public TimeSpan MissedCadenceGrace { get; set; } = TimeSpan.FromHours(1);

    /// <summary>
    /// The pending workflow-step dispatch job count (see <see cref="IWorkflowBacklogProbe"/>) above
    /// which backlog growth is flagged. Defaults to 50.
    /// </summary>
    public int QueueBacklogThreshold { get; set; } = 50;

    /// <summary>
    /// The minimum time between re-alerting on the exact same detected condition (same
    /// <see cref="ProductionHealthSignal.DedupeKey"/>), the noise safeguard <see cref="IProductionHealthSignalEmitter"/>
    /// applies. A condition that resolves and later recurs is always treated as new regardless of
    /// this interval. Defaults to 1 hour.
    /// </summary>
    public TimeSpan ReArmInterval { get; set; } = TimeSpan.FromHours(1);

    /// <summary>The cron schedule <see cref="IProductionHealthMonitorJob"/> is registered on. Defaults to every 5 minutes.</summary>
    public string CronSchedule { get; set; } = "*/5 * * * *";
}
