using AutoCast.Application.Workflow;
using AutoCast.Providers.Common;
using Microsoft.Extensions.Logging;

namespace AutoCast.Infrastructure.Workflow;

/// <summary>
/// A temporary, always-succeeding <see cref="IWorkflowStageEffect"/> that lets the workflow
/// runtime (Hangfire orchestration, dispatch, and the idempotency guard) be fully exercised
/// end-to-end before real per-stage provider calls exist.
/// </summary>
/// <remarks>
/// Building the real stage effects (script generation, rendering, thumbnail creation, and so on)
/// is out of scope for EPIC-WF and belongs to later content/media epics. Its DI registration is
/// expected to be replaced (not composed with) once those real implementations exist.
/// </remarks>
public sealed class PlaceholderWorkflowStageEffect : IWorkflowStageEffect
{
    private readonly ILogger<PlaceholderWorkflowStageEffect> _logger;

    /// <summary>
    /// Creates a <see cref="PlaceholderWorkflowStageEffect"/>.
    /// </summary>
    /// <param name="logger">The logger used to record that a stage ran with placeholder logic.</param>
    public PlaceholderWorkflowStageEffect(ILogger<PlaceholderWorkflowStageEffect> logger)
    {
        ArgumentNullException.ThrowIfNull(logger);
        _logger = logger;
    }

    /// <inheritdoc />
    public Task<ProviderOutcome<WorkflowStageEffectResult>> RunAsync(
        WorkflowStepDispatchMessage message,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(message);

        _logger.LogDebug(
            "Placeholder stage effect ran for step {StepKey} attempt {AttemptNumber}; no real provider logic is wired yet.",
            message.StepKey,
            message.AttemptNumber);

        return Task.FromResult(ProviderOutcome<WorkflowStageEffectResult>.Success(new WorkflowStageEffectResult(null)));
    }
}
