using Microsoft.Extensions.Logging;

namespace AutoCast.Application.Workflow.Diagnostics;

/// <summary>
/// Builds the structured <see cref="ILogger.BeginScope{TState}"/> state used to attach a workflow
/// step attempt's safe correlation identifiers to every log entry written while it is being
/// processed (TASK-OBS-02), extending - rather than replacing - the structured message-template
/// logging already used throughout <c>AutoCast.Application.Workflow</c>.
/// </summary>
/// <remarks>
/// The OpenTelemetry logging pipeline configured in
/// <c>ObservabilityServiceCollectionExtensions</c> sets <c>IncludeScopes = true</c>, so the fields
/// added here flow into exported log records the same way they flow into console/other
/// <see cref="ILogger"/> providers - no provider-specific code is needed to surface them.
/// </remarks>
public static class WorkflowLogScope
{
    /// <summary>
    /// Begins a logging scope carrying the given workflow-step attempt's correlation identifiers.
    /// </summary>
    /// <param name="logger">The logger to begin the scope on.</param>
    /// <param name="productionId">The owning production.</param>
    /// <param name="workflowExecutionId">The workflow execution.</param>
    /// <param name="workflowStepId">The workflow step, when already known.</param>
    /// <param name="stepKey">The stage key, when already known.</param>
    /// <param name="attemptNumber">The 1-based attempt number, when already known.</param>
    /// <returns>A disposable scope, or <see langword="null"/> if the logger does not support scopes.</returns>
    public static IDisposable? BeginStepScope(
        ILogger logger,
        Guid productionId,
        Guid workflowExecutionId,
        Guid? workflowStepId = null,
        string? stepKey = null,
        int? attemptNumber = null)
    {
        ArgumentNullException.ThrowIfNull(logger);

        var state = new Dictionary<string, object?>
        {
            [nameof(WorkflowTelemetry.Tags.ProductionId)] = productionId,
            [nameof(WorkflowTelemetry.Tags.WorkflowExecutionId)] = workflowExecutionId,
        };

        if (workflowStepId is { } stepId)
        {
            state[nameof(WorkflowTelemetry.Tags.WorkflowStepId)] = stepId;
        }

        if (stepKey is not null)
        {
            state["WorkflowStepKey"] = stepKey;
        }

        if (attemptNumber is { } attempt)
        {
            state[nameof(WorkflowTelemetry.Tags.AttemptNumber)] = attempt;
        }

        return logger.BeginScope(state);
    }
}
