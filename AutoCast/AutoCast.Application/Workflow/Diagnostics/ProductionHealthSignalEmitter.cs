using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;

namespace AutoCast.Application.Workflow.Diagnostics;

/// <summary>
/// Default <see cref="IProductionHealthSignalEmitter"/> implementation (TASK-OBS-05; GitHub issue
/// #138). Register as a singleton: the in-memory <see cref="_lastEmittedAtUtc"/> map is this
/// instance's noise-safeguard state, and must survive across detection cycles to be effective.
/// </summary>
/// <remarks>
/// This state is process-local and reset on restart (a fresh re-alert after a redeploy is an
/// accepted, documented trade-off for MVP - see the runbook under <c>docs/</c> - rather than adding a
/// persisted de-duplication store this epic's scope does not call for).
/// </remarks>
public sealed class ProductionHealthSignalEmitter(
    ILogger<ProductionHealthSignalEmitter> logger,
    ProductionHealthMonitorOptions options) : IProductionHealthSignalEmitter
{
    private readonly ILogger<ProductionHealthSignalEmitter> _logger =
        logger ?? throw new ArgumentNullException(nameof(logger));

    private readonly ProductionHealthMonitorOptions _options =
        options ?? throw new ArgumentNullException(nameof(options));

    private readonly ConcurrentDictionary<string, DateTimeOffset> _lastEmittedAtUtc = new(StringComparer.Ordinal);

    /// <inheritdoc />
    public void Emit(IReadOnlyList<ProductionHealthSignal> signals, DateTimeOffset nowUtc)
    {
        ArgumentNullException.ThrowIfNull(signals);

        var seenThisCycle = new HashSet<string>(StringComparer.Ordinal);
        foreach (var signal in signals)
        {
            seenThisCycle.Add(signal.DedupeKey);

            var isNew = !_lastEmittedAtUtc.TryGetValue(signal.DedupeKey, out var lastEmittedAtUtc);
            var rearmed = !isNew && nowUtc - lastEmittedAtUtc >= _options.ReArmInterval;
            if (!isNew && !rearmed)
            {
                // Same condition, already alerted on within the re-arm interval: suppressed to
                // avoid re-alerting on the exact same stuck step/failure every detection cycle.
                continue;
            }

            _lastEmittedAtUtc[signal.DedupeKey] = nowUtc;
            EmitOne(signal);
        }

        // A condition absent from this cycle's signals has resolved (the step completed, the
        // approval was decided, the backlog drained). Forgetting it here means that if the exact
        // same DedupeKey is detected again later, it is treated as a brand-new occurrence - an
        // immediate re-alert rather than one silently held back by a stale re-arm timer from
        // before the recovery.
        foreach (var resolvedKey in _lastEmittedAtUtc.Keys.Where(key => !seenThisCycle.Contains(key)).ToArray())
        {
            _lastEmittedAtUtc.TryRemove(resolvedKey, out _);
        }
    }

    private void EmitOne(ProductionHealthSignal signal)
    {
        var tags = new List<KeyValuePair<string, object?>>(6)
        {
            new(WorkflowTelemetry.Tags.SignalKind, signal.Kind.ToString())
        };
        AddIfPresent(tags, WorkflowTelemetry.Tags.ChannelId, signal.ChannelId);
        AddIfPresent(tags, WorkflowTelemetry.Tags.ProductionId, signal.ProductionId);
        AddIfPresent(tags, WorkflowTelemetry.Tags.WorkflowStepId, signal.WorkflowStepId);
        AddIfPresent(tags, WorkflowTelemetry.Tags.WorkflowStepKey, signal.WorkflowStepKey);
        WorkflowTelemetry.ProductionHealthSignals.Add(1, tags.ToArray());

        using var scope = _logger.BeginScope(new Dictionary<string, object?>
        {
            [WorkflowTelemetry.Tags.SignalKind] = signal.Kind.ToString(),
            [WorkflowTelemetry.Tags.ChannelId] = signal.ChannelId,
            [WorkflowTelemetry.Tags.ProductionId] = signal.ProductionId,
            [WorkflowTelemetry.Tags.WorkflowStepId] = signal.WorkflowStepId,
            [WorkflowTelemetry.Tags.WorkflowStepKey] = signal.WorkflowStepKey,
            ["autocast.workflow_step.attempt"] = signal.AttemptNumber,
            ["autocast.calendar_slot.id"] = signal.CalendarSlotId
        });
        _logger.LogWarning("Production health signal detected: {SignalMessage}", signal.Message);
    }

    private static void AddIfPresent<TValue>(List<KeyValuePair<string, object?>> tags, string key, TValue? value)
        where TValue : struct
    {
        if (value is { } present)
        {
            tags.Add(new KeyValuePair<string, object?>(key, present.ToString()));
        }
    }

    private static void AddIfPresent(List<KeyValuePair<string, object?>> tags, string key, string? value)
    {
        if (!string.IsNullOrEmpty(value))
        {
            tags.Add(new KeyValuePair<string, object?>(key, value));
        }
    }
}
