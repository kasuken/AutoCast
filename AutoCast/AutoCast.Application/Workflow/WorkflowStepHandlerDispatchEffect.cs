using AutoCast.Providers.Common;
using Microsoft.Extensions.Logging;

namespace AutoCast.Application.Workflow;

/// <summary>
/// The <see cref="IWorkflowStageEffect"/> registered with the workflow runtime (EPIC-WF) once
/// real per-stage content jobs exist (EPIC-CONTENT): routes each dispatched message to the
/// <see cref="IWorkflowStepHandler"/> whose <see cref="IWorkflowStepHandler.StepKey"/> matches
/// <see cref="WorkflowStepDispatchMessage.StepKey"/>. A step key with no registered handler yet
/// (a pipeline stage not built by this epic, e.g. rendering or thumbnail generation) falls back to
/// the same always-succeeding no-op behavior <c>PlaceholderWorkflowStageEffect</c> provided, so
/// those stages keep working exactly as before until their own job is added - this class is a
/// superset, not a replacement that must land all at once.
/// </summary>
public sealed class WorkflowStepHandlerDispatchEffect : IWorkflowStageEffect
{
    private readonly IReadOnlyDictionary<string, IWorkflowStepHandler> _handlersByStepKey;
    private readonly ILogger<WorkflowStepHandlerDispatchEffect> _logger;

    /// <summary>
    /// Creates a <see cref="WorkflowStepHandlerDispatchEffect"/>.
    /// </summary>
    /// <param name="handlers">Every registered step handler; step keys must be unique.</param>
    /// <param name="logger">The logger used to record placeholder fallbacks and routing.</param>
    public WorkflowStepHandlerDispatchEffect(
        IEnumerable<IWorkflowStepHandler> handlers, ILogger<WorkflowStepHandlerDispatchEffect> logger)
    {
        ArgumentNullException.ThrowIfNull(handlers);
        ArgumentNullException.ThrowIfNull(logger);
        _handlersByStepKey = handlers.ToDictionary(handler => handler.StepKey, StringComparer.Ordinal);
        _logger = logger;
    }

    /// <inheritdoc />
    public Task<ProviderOutcome<WorkflowStageEffectResult>> RunAsync(
        WorkflowStepDispatchMessage message, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(message);

        if (_handlersByStepKey.TryGetValue(message.StepKey, out var handler))
        {
            return handler.RunAsync(message, cancellationToken);
        }

        _logger.LogDebug(
            "No workflow step handler registered for step key {StepKey}; running the placeholder no-op effect.",
            message.StepKey);
        return Task.FromResult(ProviderOutcome<WorkflowStageEffectResult>.Success(new WorkflowStageEffectResult(null)));
    }
}
