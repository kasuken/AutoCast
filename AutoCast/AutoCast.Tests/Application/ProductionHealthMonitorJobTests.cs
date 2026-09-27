using AutoCast.Application.Workflow.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace AutoCast.Tests.Application;

/// <summary>
/// Unit tests for <see cref="ProductionHealthMonitorJob"/> (TASK-OBS-05; GitHub issue #138): proves
/// it composes detection and emission in order, passing the same clock-derived time to both, without
/// depending on a real detector/emitter implementation.
/// </summary>
public sealed class ProductionHealthMonitorJobTests
{
    [Fact]
    public async Task RunAsync_detects_then_emits_with_the_same_current_time()
    {
        var now = DateTimeOffset.UtcNow;
        var clock = new FakeTimeProvider(now);
        var signal = new ProductionHealthSignal
        {
            Kind = ProductionHealthSignalKind.QueueBacklogGrowth,
            DedupeKey = "job-test",
            Message = "Backlog is high.",
            DetectedAtUtc = now
        };
        var detector = new FakeDetector([signal]);
        var emitter = new FakeEmitter();

        var job = new ProductionHealthMonitorJob(detector, emitter, clock, NullLogger<ProductionHealthMonitorJob>.Instance);
        await job.RunAsync(CancellationToken.None);

        Assert.Equal(now, detector.ReceivedNowUtc);
        Assert.NotNull(emitter.ReceivedSignals);
        Assert.Same(signal, Assert.Single(emitter.ReceivedSignals!));
        Assert.Equal(now, emitter.ReceivedNowUtc);
    }

    [Fact]
    public async Task RunAsync_still_calls_emit_when_detection_finds_nothing()
    {
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        var detector = new FakeDetector([]);
        var emitter = new FakeEmitter();

        var job = new ProductionHealthMonitorJob(detector, emitter, clock, NullLogger<ProductionHealthMonitorJob>.Instance);
        await job.RunAsync(CancellationToken.None);

        Assert.NotNull(emitter.ReceivedSignals);
        Assert.Empty(emitter.ReceivedSignals!);
    }

    private sealed class FakeDetector(IReadOnlyList<ProductionHealthSignal> signals) : IProductionHealthDetector
    {
        public DateTimeOffset? ReceivedNowUtc { get; private set; }

        public Task<IReadOnlyList<ProductionHealthSignal>> DetectAsync(DateTimeOffset nowUtc, CancellationToken cancellationToken)
        {
            ReceivedNowUtc = nowUtc;
            return Task.FromResult(signals);
        }
    }

    private sealed class FakeEmitter : IProductionHealthSignalEmitter
    {
        public IReadOnlyList<ProductionHealthSignal>? ReceivedSignals { get; private set; }
        public DateTimeOffset? ReceivedNowUtc { get; private set; }

        public void Emit(IReadOnlyList<ProductionHealthSignal> signals, DateTimeOffset nowUtc)
        {
            ReceivedSignals = signals;
            ReceivedNowUtc = nowUtc;
        }
    }
}
