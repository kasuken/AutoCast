namespace AutoCast.Application.Workflow.Diagnostics;

/// <summary>
/// Turns detected <see cref="ProductionHealthSignal"/>s into an actual, queryable/alertable log
/// record and <see cref="WorkflowTelemetry.ProductionHealthSignals"/> metric emission, applying the
/// noise safeguards (TASK-OBS-05; GitHub issue #138) that keep a persistently stuck step from
/// re-alerting on every detection cycle.
/// </summary>
/// <remarks>
/// Implementations hold the de-duplication/re-arm state across calls, so a real implementation must
/// be registered as a singleton (a fresh instance per call would defeat the noise safeguard
/// entirely). <see cref="IProductionHealthDetector"/> stays a stateless, pure reader precisely so
/// this stateful bookkeeping lives in one place instead of being smeared across detection logic.
/// </remarks>
public interface IProductionHealthSignalEmitter
{
    /// <summary>
    /// Emits every signal from <paramref name="signals"/> that is either new or past its re-arm
    /// interval since it was last emitted, and forgets the de-duplication state for any previously
    /// seen condition absent from <paramref name="signals"/> (so, should it recur later, it is
    /// treated as new rather than waiting out a stale re-arm timer).
    /// </summary>
    /// <param name="signals">Every condition <see cref="IProductionHealthDetector.DetectAsync"/> found on this cycle.</param>
    /// <param name="nowUtc">The current time, used to evaluate the re-arm interval.</param>
    void Emit(IReadOnlyList<ProductionHealthSignal> signals, DateTimeOffset nowUtc);
}
