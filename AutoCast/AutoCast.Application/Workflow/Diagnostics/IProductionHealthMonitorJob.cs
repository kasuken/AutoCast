namespace AutoCast.Application.Workflow.Diagnostics;

/// <summary>
/// The periodic-job entry point composing <see cref="IProductionHealthDetector"/> and
/// <see cref="IProductionHealthSignalEmitter"/> into one detection cycle (TASK-OBS-05; GitHub issue
/// #138), invoked on a recurring schedule - mirroring the existing
/// <see cref="IWorkflowRetryProcessor.ProcessRetryAsync"/> pattern of a Hangfire-invocable interface
/// method, the closest established periodic/scheduled-invocation style already in this codebase (see
/// <c>HangfireWorkflowRetryScheduler</c>), rather than a bespoke <c>IHostedService</c> polling loop.
/// </summary>
public interface IProductionHealthMonitorJob
{
    /// <summary>Runs one detection-and-emission cycle.</summary>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    Task RunAsync(CancellationToken cancellationToken);
}
