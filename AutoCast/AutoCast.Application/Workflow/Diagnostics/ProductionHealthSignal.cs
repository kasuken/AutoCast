namespace AutoCast.Application.Workflow.Diagnostics;

/// <summary>
/// The bounded set of "stuck, failing, or delayed" conditions <see cref="IProductionHealthDetector"/>
/// can detect (TASK-OBS-05; GitHub issue #138).
/// </summary>
public enum ProductionHealthSignalKind
{
    /// <summary>A <c>WorkflowStep</c> has been <c>Running</c> longer than the configured age threshold with no progress.</summary>
    StuckRunningStep = 1,

    /// <summary>A <c>WorkflowStep</c> has been <c>WaitingForApproval</c> longer than the configured age threshold.</summary>
    StuckWaitingForApprovalStep,

    /// <summary>A <c>Production</c>'s currently failed step has exhausted its retry budget (not retryable) and needs manual intervention.</summary>
    RetryBudgetExhausted,

    /// <summary>The workflow-step dispatch backlog (pending/scheduled/processing jobs) exceeds the configured threshold.</summary>
    QueueBacklogGrowth,

    /// <summary>A planned <c>CalendarSlot</c>'s scheduled time has passed (beyond a grace period) without completing.</summary>
    MissedPublishingCadence
}

/// <summary>
/// A single detected "stuck, failing, or delayed" condition (TASK-OBS-05; GitHub issue #138),
/// carrying enough Production/step/channel context that an operator (or a future Azure Monitor alert
/// rule built on <see cref="AutoCast.Application.Workflow.Diagnostics.WorkflowTelemetry.ProductionHealthSignals"/>)
/// can locate the affected record without direct database inspection.
/// </summary>
/// <remarks>
/// Every field here is one of this codebase's allowed correlation fields (see docs/DEVELOPMENT.md
/// "Credential and sensitive-payload redaction") - an id, a stage/signal kind, an attempt count, or a
/// human-readable, secret-free <see cref="Message"/> built only from those same ids and counts. It
/// never carries a provider payload or any content pulled from a `ContentIdea`/`Script`/etc.
/// </remarks>
public sealed record ProductionHealthSignal
{
    /// <summary>The kind of condition detected.</summary>
    public required ProductionHealthSignalKind Kind { get; init; }

    /// <summary>
    /// A stable identifier for the specific affected entity (e.g. a WorkflowStep or CalendarSlot id),
    /// used by <see cref="IProductionHealthSignalEmitter"/> to avoid re-alerting on the exact same
    /// condition every detection cycle. Two signals for the same underlying condition across cycles
    /// must produce the same <see cref="DedupeKey"/>; a genuinely new occurrence (a new attempt, a
    /// different slot) must produce a different one.
    /// </summary>
    public required string DedupeKey { get; init; }

    /// <summary>The owning Channel, when known.</summary>
    public Guid? ChannelId { get; init; }

    /// <summary>The affected Production, when known.</summary>
    public Guid? ProductionId { get; init; }

    /// <summary>The affected WorkflowExecution, when known.</summary>
    public Guid? WorkflowExecutionId { get; init; }

    /// <summary>The affected WorkflowStep, when known.</summary>
    public Guid? WorkflowStepId { get; init; }

    /// <summary>The affected workflow stage key (e.g. <c>"generate-script"</c>), when known.</summary>
    public string? WorkflowStepKey { get; init; }

    /// <summary>The affected step's 1-based attempt number, when known.</summary>
    public int? AttemptNumber { get; init; }

    /// <summary>The affected CalendarSlot, when known.</summary>
    public Guid? CalendarSlotId { get; init; }

    /// <summary>A human-readable, secret-free description of the condition, safe to log verbatim.</summary>
    public required string Message { get; init; }

    /// <summary>The UTC time this condition was detected.</summary>
    public required DateTimeOffset DetectedAtUtc { get; init; }
}
