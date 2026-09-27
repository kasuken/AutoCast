using System.Collections.Concurrent;
using System.Diagnostics.Metrics;
using AutoCast.Application.Workflow.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;

namespace AutoCast.Tests.Application;

/// <summary>
/// Unit tests for <see cref="ProductionHealthSignalEmitter"/> (TASK-OBS-05; GitHub issue #138),
/// covering the noise safeguard (no re-alert on the exact same condition every cycle, re-alert after
/// the re-arm interval, immediate re-alert after a recovery-then-recurrence) and the metric it
/// records on <see cref="WorkflowTelemetry.ProductionHealthSignals"/> - the shared
/// <c>AutoCast.Workflow</c> Meter, per TASK-OBS-05's instruction to reuse it rather than adding a
/// parallel one.
/// </summary>
/// <remarks>
/// Each test uses its own unique Production id (never a fixed one) so its <see cref="MeterListener"/>
/// - which necessarily observes the whole process-wide <see cref="WorkflowTelemetry.Meter"/> - can
/// unambiguously filter to its own recorded measurements, since this assembly runs test collections
/// in parallel; this mirrors <c>ProviderCallExecutorTelemetryTests</c>/<c>WorkflowMetricsTests</c>'
/// own convention of filtering a shared Meter's measurements by a per-test-unique tag value.
/// </remarks>
public sealed class ProductionHealthSignalEmitterTests
{
    private static readonly ProductionHealthMonitorOptions Options = new() { ReArmInterval = TimeSpan.FromHours(1) };

    [Fact]
    public void Emit_records_a_metric_and_log_for_a_new_signal()
    {
        var productionId = Guid.NewGuid();
        using var listener = ListenToWorkflowMeter();
        var measurements = new ConcurrentQueue<RecordedMeasurement>();
        listener.SetMeasurementEventCallback<long>((instrument, value, tags, _) =>
            measurements.Enqueue(new RecordedMeasurement(instrument.Name, value, tags.ToArray())));
        listener.Start();

        var emitter = new ProductionHealthSignalEmitter(NullLogger<ProductionHealthSignalEmitter>.Instance, Options);
        var now = DateTimeOffset.UtcNow;

        emitter.Emit([StuckRunningSignal(UniqueKey(), productionId, now)], now);

        var measurement = Assert.Single(measurements, m => ForProduction(m, productionId));
        Assert.Equal(1L, measurement.Value);
        Assert.Equal(
            nameof(ProductionHealthSignalKind.StuckRunningStep),
            Assert.Single(measurement.Tags, t => t.Key == WorkflowTelemetry.Tags.SignalKind).Value);
    }

    [Fact]
    public void Emit_suppresses_the_same_signal_within_the_rearm_interval()
    {
        var productionId = Guid.NewGuid();
        var dedupeKey = UniqueKey();
        using var listener = ListenToWorkflowMeter();
        var measurements = new ConcurrentQueue<RecordedMeasurement>();
        listener.SetMeasurementEventCallback<long>((instrument, value, tags, _) =>
            measurements.Enqueue(new RecordedMeasurement(instrument.Name, value, tags.ToArray())));
        listener.Start();

        var emitter = new ProductionHealthSignalEmitter(NullLogger<ProductionHealthSignalEmitter>.Instance, Options);
        var firstCycle = DateTimeOffset.UtcNow;

        emitter.Emit([StuckRunningSignal(dedupeKey, productionId, firstCycle)], firstCycle);
        emitter.Emit([StuckRunningSignal(dedupeKey, productionId, firstCycle)], firstCycle + TimeSpan.FromMinutes(5));
        emitter.Emit([StuckRunningSignal(dedupeKey, productionId, firstCycle)], firstCycle + TimeSpan.FromMinutes(30));

        Assert.Single(measurements, m => ForProduction(m, productionId));
    }

    [Fact]
    public void Emit_reemits_the_same_signal_once_the_rearm_interval_elapses()
    {
        var productionId = Guid.NewGuid();
        var dedupeKey = UniqueKey();
        using var listener = ListenToWorkflowMeter();
        var measurements = new ConcurrentQueue<RecordedMeasurement>();
        listener.SetMeasurementEventCallback<long>((instrument, value, tags, _) =>
            measurements.Enqueue(new RecordedMeasurement(instrument.Name, value, tags.ToArray())));
        listener.Start();

        var emitter = new ProductionHealthSignalEmitter(NullLogger<ProductionHealthSignalEmitter>.Instance, Options);
        var firstCycle = DateTimeOffset.UtcNow;

        emitter.Emit([StuckRunningSignal(dedupeKey, productionId, firstCycle)], firstCycle);
        emitter.Emit(
            [StuckRunningSignal(dedupeKey, productionId, firstCycle)],
            firstCycle + Options.ReArmInterval + TimeSpan.FromSeconds(1));

        Assert.Equal(2, measurements.Count(m => ForProduction(m, productionId)));
    }

    [Fact]
    public void Emit_reemits_immediately_after_a_signal_recovers_and_then_recurs()
    {
        var productionId = Guid.NewGuid();
        var dedupeKey = UniqueKey();
        using var listener = ListenToWorkflowMeter();
        var measurements = new ConcurrentQueue<RecordedMeasurement>();
        listener.SetMeasurementEventCallback<long>((instrument, value, tags, _) =>
            measurements.Enqueue(new RecordedMeasurement(instrument.Name, value, tags.ToArray())));
        listener.Start();

        var emitter = new ProductionHealthSignalEmitter(NullLogger<ProductionHealthSignalEmitter>.Instance, Options);
        var firstCycle = DateTimeOffset.UtcNow;

        // Cycle 1: the condition is present.
        emitter.Emit([StuckRunningSignal(dedupeKey, productionId, firstCycle)], firstCycle);
        // Cycle 2 (a moment later, well within the re-arm interval): the step recovered - no
        // signals at all this cycle.
        emitter.Emit([], firstCycle + TimeSpan.FromMinutes(1));
        // Cycle 3 (still within the re-arm interval): the exact same condition recurs. A genuine
        // state change (recovered, then recurred) must re-alert immediately rather than waiting out
        // the re-arm interval from cycle 1.
        emitter.Emit([StuckRunningSignal(dedupeKey, productionId, firstCycle)], firstCycle + TimeSpan.FromMinutes(2));

        Assert.Equal(2, measurements.Count(m => ForProduction(m, productionId)));
    }

    [Fact]
    public void Emit_treats_different_dedupe_keys_independently()
    {
        var productionA = Guid.NewGuid();
        var productionB = Guid.NewGuid();
        using var listener = ListenToWorkflowMeter();
        var measurements = new ConcurrentQueue<RecordedMeasurement>();
        listener.SetMeasurementEventCallback<long>((instrument, value, tags, _) =>
            measurements.Enqueue(new RecordedMeasurement(instrument.Name, value, tags.ToArray())));
        listener.Start();

        var emitter = new ProductionHealthSignalEmitter(NullLogger<ProductionHealthSignalEmitter>.Instance, Options);
        var now = DateTimeOffset.UtcNow;

        emitter.Emit(
            [StuckRunningSignal(UniqueKey(), productionA, now), StuckRunningSignal(UniqueKey(), productionB, now)], now);

        Assert.Single(measurements, m => ForProduction(m, productionA));
        Assert.Single(measurements, m => ForProduction(m, productionB));
    }

    private static ProductionHealthSignal StuckRunningSignal(string dedupeKey, Guid productionId, DateTimeOffset detectedAtUtc) =>
        new()
        {
            Kind = ProductionHealthSignalKind.StuckRunningStep,
            DedupeKey = dedupeKey,
            ProductionId = productionId,
            WorkflowStepId = Guid.NewGuid(),
            WorkflowStepKey = "generate-script",
            Message = $"Production {productionId} is stuck.",
            DetectedAtUtc = detectedAtUtc
        };

    private static string UniqueKey() => $"emitter-test-{Guid.NewGuid():N}";

    /// <summary>
    /// Matches a measurement by instrument name and its <c>ProductionId</c> tag - not just
    /// instrument name - because this metric's tag set does not include the DedupeKey directly, and
    /// a listener observing the whole process-wide Meter must otherwise disambiguate this test's own
    /// measurement from another concurrently running test's.
    /// </summary>
    private static bool ForProduction(RecordedMeasurement measurement, Guid productionId) =>
        measurement.InstrumentName == "autocast.workflow.health_signal" &&
        measurement.Tags.Any(tag => tag.Key == WorkflowTelemetry.Tags.ProductionId && Equals(tag.Value, productionId.ToString()));

    private static MeterListener ListenToWorkflowMeter()
    {
        var listener = new MeterListener
        {
            InstrumentPublished = (instrument, subscribedListener) =>
            {
                if (instrument.Meter.Name == WorkflowTelemetry.MeterName)
                {
                    subscribedListener.EnableMeasurementEvents(instrument);
                }
            }
        };
        return listener;
    }

    private readonly record struct RecordedMeasurement(string InstrumentName, object Value, KeyValuePair<string, object?>[] Tags);
}
