using AutoCast.Application.Abstractions;
using AutoCast.Application.Workflow;
using AutoCast.Domain.Common;
using AutoCast.Domain.Enums;
using AutoCast.Domain.Productions;
using AutoCast.Providers.Common;
using Microsoft.Extensions.Logging;

namespace AutoCast.Application.Media;

/// <summary>
/// The <see cref="IWorkflowStepHandler"/> for <see cref="MediaWorkflowStepKeys.GenerateSceneBriefs"/>
/// (TASK-MEDIA-02): derives one <see cref="SceneBrief"/> per <see cref="ScriptSection"/> from the
/// production's current ready script, attached to a fresh <see cref="VideoRender"/> version.
/// </summary>
/// <remarks>
/// <para>
/// <b>Prompt.</b> Each scene's prompt is a lightly templated version of its section's visual
/// direction - <c>"{section title}: {visual direction}"</c> - so the RunPod/Wan 2.2 prompt keeps a
/// human-readable label without discarding the script author's exact visual guidance.
/// </para>
/// <para>
/// <b>Duration.</b> The channel's target video duration is split evenly across the script's
/// sections (integer division, floor), then capped at <see cref="MediaOptions.MaxSceneDurationSeconds"/>
/// (DISC-07's Wan 2.2 6-second clip guardrail) and floored at 1 second, since Wan 2.2 renders short
/// clips per scene rather than one continuous take (AGENTS.md).
/// </para>
/// <para>
/// <b>Provenance across script revisions.</b> A new ready script version always gets its own new
/// <see cref="VideoRender"/> (and therefore its own fresh set of <see cref="SceneBrief"/>s) rather
/// than reusing or half-updating a prior version's render, so scenes never straddle two script
/// revisions. Idempotency for a retry of the *same* script version is a domain-level check: if a
/// <see cref="VideoRender"/> already has scenes linked to the current script, this handler treats
/// scene generation for that version as already done and returns without mutating anything further.
/// </para>
/// </remarks>
public sealed class GenerateSceneBriefsJob(
    IWorkflowExecutionRepository workflowExecutionRepository,
    IChannelRepository channelRepository,
    MediaOptions options,
    TimeProvider timeProvider,
    ILogger<GenerateSceneBriefsJob> logger) : IWorkflowStepHandler
{
    private readonly IWorkflowExecutionRepository _workflowExecutionRepository =
        workflowExecutionRepository ?? throw new ArgumentNullException(nameof(workflowExecutionRepository));

    private readonly IChannelRepository _channelRepository =
        channelRepository ?? throw new ArgumentNullException(nameof(channelRepository));

    private readonly MediaOptions _options = options ?? throw new ArgumentNullException(nameof(options));
    private readonly TimeProvider _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
    private readonly ILogger<GenerateSceneBriefsJob> _logger = logger ?? throw new ArgumentNullException(nameof(logger));

    /// <inheritdoc />
    public string StepKey => MediaWorkflowStepKeys.GenerateSceneBriefs;

    /// <inheritdoc />
    public async Task<ProviderOutcome<WorkflowStageEffectResult>> RunAsync(
        WorkflowStepDispatchMessage message, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(message);

        var production = await _workflowExecutionRepository
            .FindByWorkflowExecutionIdAsync(message.WorkflowExecutionId, cancellationToken)
            .ConfigureAwait(false)
            ?? throw new WorkflowStepDispatchException(
                $"Workflow execution '{message.WorkflowExecutionId}' does not exist.", isPermanent: true);

        var channel = await _channelRepository.FindAsync(production.ChannelId, cancellationToken).ConfigureAwait(false)
            ?? throw new WorkflowStepDispatchException(
                $"Channel '{production.ChannelId}' owning production '{production.Id}' does not exist.", isPermanent: true);

        var script = production.Scripts
            .Where(candidate => candidate.Status == ScriptStatus.Ready)
            .OrderByDescending(candidate => candidate.VersionNumber)
            .FirstOrDefault();
        if (script is null)
        {
            return Failed(message.WorkflowStepId, "No ready script exists for this production yet.");
        }

        var existingRender = production.VideoRenders
            .FirstOrDefault(render => render.Scenes.Any(scene => scene.ScriptId == script.Id));
        if (existingRender is not null)
        {
            _logger.LogInformation(
                "Scene briefs for script version {VersionNumber} of production {ProductionId} already exist on render {RenderId}; skipping.",
                script.VersionNumber,
                production.Id,
                existingRender.Id);
            return ProviderOutcome<WorkflowStageEffectResult>.Success(new WorkflowStageEffectResult(null));
        }

        var sections = script.Sections.OrderBy(section => section.Order).ToArray();
        if (sections.Length == 0)
        {
            return Failed(message.WorkflowStepId, "The ready script has no sections to derive scenes from.");
        }

        var targetDurationSeconds = channel.Profile.TargetDurationMinutes * 60;
        if (targetDurationSeconds <= 0)
        {
            return Failed(message.WorkflowStepId, "The channel's target duration is not positive.");
        }

        var perSceneDuration = Math.Clamp(
            targetDurationSeconds / sections.Length, 1, _options.MaxSceneDurationSeconds);

        var providerName = ResolveVideoProviderName(channel);
        var now = _timeProvider.GetUtcNow();

        VideoRender render;
        try
        {
            render = production.AddVideoRender(providerName, now);
            var order = 1;
            foreach (var section in sections)
            {
                if (string.IsNullOrWhiteSpace(section.VisualDirection))
                {
                    return Failed(message.WorkflowStepId, $"Section '{section.Title}' has no visual direction to derive a scene from.");
                }

                var prompt = $"{section.Title}: {section.VisualDirection}";
                production.AddSceneBrief(render.Id, script.Id, section.Id, order, perSceneDuration, prompt, now);
                order++;
            }
        }
        catch (DomainRuleViolationException ex)
        {
            return Failed(message.WorkflowStepId, $"Scene brief generation failed domain validation: {ex.Message}");
        }
        catch (ArgumentException ex)
        {
            return Failed(message.WorkflowStepId, $"Scene brief generation failed domain validation: {ex.Message}");
        }

        _logger.LogInformation(
            "Persisted {SceneCount} scene briefs for script version {VersionNumber} of production {ProductionId} on render version {RenderVersion}.",
            sections.Length,
            script.VersionNumber,
            production.Id,
            render.VersionNumber);

        return ProviderOutcome<WorkflowStageEffectResult>.Success(new WorkflowStageEffectResult(null));
    }

    private string ResolveVideoProviderName(Domain.Channels.Channel channel)
    {
        var configuration = channel.ProviderConfigurations
            .FirstOrDefault(candidate => candidate.Kind == ProviderKind.Video && candidate.IsEnabled);
        return configuration is null || string.IsNullOrWhiteSpace(configuration.ProviderName)
            ? _options.DefaultVideoProviderName
            : configuration.ProviderName;
    }

    private static ProviderOutcome<WorkflowStageEffectResult> Failed(Guid correlationId, string message) =>
        ProviderOutcome<WorkflowStageEffectResult>.Failed(ProviderFailure.Create(
            ProviderFailureCategory.Validation,
            "GenerateSceneBriefsJob",
            message,
            correlationId,
            DateTimeOffset.UtcNow));
}
