using Microsoft.Extensions.Logging;

namespace AutoCast.Application.Workflow.Diagnostics;

/// <summary>
/// Default <see cref="IProductionHealthMonitorJob"/> implementation (TASK-OBS-05; GitHub issue
/// #138): detect, then emit.
/// </summary>
public sealed class ProductionHealthMonitorJob(
    IProductionHealthDetector detector,
    IProductionHealthSignalEmitter emitter,
    TimeProvider timeProvider,
    ILogger<ProductionHealthMonitorJob> logger) : IProductionHealthMonitorJob
{
    private readonly IProductionHealthDetector _detector = detector ?? throw new ArgumentNullException(nameof(detector));
    private readonly IProductionHealthSignalEmitter _emitter = emitter ?? throw new ArgumentNullException(nameof(emitter));
    private readonly TimeProvider _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
    private readonly ILogger<ProductionHealthMonitorJob> _logger = logger ?? throw new ArgumentNullException(nameof(logger));

    /// <inheritdoc />
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        var nowUtc = _timeProvider.GetUtcNow();
        var signals = await _detector.DetectAsync(nowUtc, cancellationToken).ConfigureAwait(false);
        _emitter.Emit(signals, nowUtc);
        _logger.LogDebug(
            "Production health detection cycle completed with {SignalCount} signal(s) detected.", signals.Count);
    }
}
