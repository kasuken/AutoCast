using AutoCast.Application.Abstractions;
using AutoCast.Application.Workflow;
using AutoCast.Domain.Artifacts;
using AutoCast.Domain.Common;
using AutoCast.Domain.Enums;
using AutoCast.Domain.Productions;
using AutoCast.Providers.Common;
using AutoCast.Providers.Llm;
using Microsoft.Extensions.Logging;

namespace AutoCast.Application.Content;

/// <summary>
/// The <see cref="IWorkflowStepHandler"/> for <see cref="ContentWorkflowStepKeys.GenerateScript"/>
/// (TASK-CONTENT-04): builds a <see cref="ScriptGenerationRequest"/> from the production's accepted
/// topic, its most recently completed ("Ready") research document, and the owning channel's
/// strategy/profile, calls the configured <see cref="ILLMProvider"/>, re-validates the returned
/// <see cref="ScriptArtifact"/> at the trust boundary, and persists it as a new, additive
/// <c>Script</c> version - never overwriting a prior version, per AGENTS.md's "all generated title
/// candidates are persisted" spirit applied to scripts.
/// </summary>
/// <remarks>
/// <see cref="ScriptGenerationRequest"/> (an already-defined provider contract) carries no field for
/// prior script hooks, unlike <c>ScriptReviewRequest</c>, which does. Recent-hook repetition
/// avoidance is therefore not injected as generation-time guidance here; it is enforced
/// deterministically, after the fact, by <c>ReviewScriptJob</c>'s Jaccard-similarity check
/// (TASK-CONTENT-05, DISC-02), which independently re-derives the channel's recent hooks when it
/// runs. Extending <see cref="ILLMProvider"/>'s contract to add generation-time hook guidance was
/// judged out of scope for this narrow, additive job.
/// </remarks>
public sealed class GenerateScriptJob(
    IWorkflowExecutionRepository workflowExecutionRepository,
    IChannelRepository channelRepository,
    ILLMProvider llmProvider,
    TimeProvider timeProvider,
    ILogger<GenerateScriptJob> logger) : IWorkflowStepHandler
{
    private static readonly TimeSpan CallTimeout = TimeSpan.FromSeconds(120);

    private readonly IWorkflowExecutionRepository _workflowExecutionRepository =
        workflowExecutionRepository ?? throw new ArgumentNullException(nameof(workflowExecutionRepository));

    private readonly IChannelRepository _channelRepository =
        channelRepository ?? throw new ArgumentNullException(nameof(channelRepository));

    private readonly ILLMProvider _llmProvider = llmProvider ?? throw new ArgumentNullException(nameof(llmProvider));
    private readonly TimeProvider _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
    private readonly ILogger<GenerateScriptJob> _logger = logger ?? throw new ArgumentNullException(nameof(logger));

    /// <inheritdoc />
    public string StepKey => ContentWorkflowStepKeys.GenerateScript;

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

        var research = production.ResearchDocuments
            .Where(document => document.Status == ResearchDocumentStatus.Ready)
            .OrderByDescending(document => document.VersionNumber)
            .FirstOrDefault();
        if (research is null)
        {
            return Failed(message.WorkflowStepId, "No ready research document exists for this production yet.");
        }

        var versionNumber = production.Scripts.Count == 0
            ? 1
            : production.Scripts.Max(script => script.VersionNumber) + 1;

        var request = new ScriptGenerationRequest
        {
            Topic = production.ContentIdea.ToArtifact(),
            Research = research.ToArtifact(),
            Tone = channel.Profile.Tone,
            CallToActionGuidance = channel.Profile.CallToAction,
            TargetDurationSeconds = channel.Profile.TargetDurationMinutes * 60,
            VersionNumber = versionNumber
        };

        var options = ProviderCallOptions.Create(CallTimeout, message.WorkflowStepId);
        var outcome = await _llmProvider.GenerateScriptAsync(request, options, cancellationToken).ConfigureAwait(false);
        if (!outcome.IsSuccess)
        {
            return ProviderOutcome<WorkflowStageEffectResult>.Failed(outcome.Failure!);
        }

        var artifact = outcome.Value!;
        try
        {
            artifact.Validate();
        }
        catch (ArtifactContractException ex)
        {
            return Failed(message.WorkflowStepId, $"The language model provider returned an invalid script: {ex.Message}");
        }

        var now = _timeProvider.GetUtcNow();
        var sections = artifact.Sections
            .OrderBy(section => section.Order)
            .Select(section => new ScriptSectionDraft(section.Order, section.Title, section.Narration, section.VisualDirection));

        Script script;
        try
        {
            script = production.AddScript(artifact.Hook, artifact.Intro, sections, artifact.Conclusion, artifact.CallToAction, now);
        }
        catch (DomainRuleViolationException ex)
        {
            return Failed(message.WorkflowStepId, $"The generated script failed domain validation: {ex.Message}");
        }
        catch (ArgumentException ex)
        {
            return Failed(message.WorkflowStepId, $"The generated script failed domain validation: {ex.Message}");
        }

        _logger.LogInformation(
            "Persisted script version {VersionNumber} ({ScriptId}) for production {ProductionId} from provider {ProviderName} (prompt {PromptVersion}).",
            script.VersionNumber,
            script.Id,
            production.Id,
            artifact.Provenance?.ProviderName,
            artifact.Provenance?.PromptVersion);

        // No canonical script.json is written to Blob Storage here: see the identical note in
        // ResearchTopicJob - that integration has not landed yet in this codebase.
        return ProviderOutcome<WorkflowStageEffectResult>.Success(new WorkflowStageEffectResult(null));
    }

    private static ProviderOutcome<WorkflowStageEffectResult> Failed(Guid correlationId, string message) =>
        ProviderOutcome<WorkflowStageEffectResult>.Failed(ProviderFailure.Create(
            ProviderFailureCategory.Validation,
            "GenerateScriptJob",
            message,
            correlationId,
            DateTimeOffset.UtcNow));
}
