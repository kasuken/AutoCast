namespace AutoCast.Application.Workflow.Diagnostics;

/// <summary>
/// Detects "stuck, failing, or delayed" Production conditions (TASK-OBS-05; GitHub issue #138): a
/// pure, side-effect-free read over current state - it never logs, never records a metric, and never
/// mutates anything. <see cref="IProductionHealthSignalEmitter"/> is the seam responsible for turning
/// a detected <see cref="ProductionHealthSignal"/> into an actual log record/metric, including the
/// noise safeguards (de-duplication, re-arm interval) that belong to emission, not detection.
/// </summary>
public interface IProductionHealthDetector
{
    /// <summary>
    /// Runs one detection cycle against current state.
    /// </summary>
    /// <param name="nowUtc">The current time, used to compute step/slot ages against the configured thresholds.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>Every condition detected on this cycle, in no particular order.</returns>
    Task<IReadOnlyList<ProductionHealthSignal>> DetectAsync(DateTimeOffset nowUtc, CancellationToken cancellationToken);
}
