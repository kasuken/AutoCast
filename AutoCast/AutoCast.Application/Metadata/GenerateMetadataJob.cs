using AutoCast.Application.Abstractions;
using AutoCast.Application.Content;
using AutoCast.Application.Storage;
using AutoCast.Application.Workflow;
using AutoCast.Domain.Artifacts;
using AutoCast.Domain.Common;
using AutoCast.Domain.Enums;
using AutoCast.Domain.Productions;
using AutoCast.Providers.Common;
using AutoCast.Providers.Llm;
using AutoCast.Providers.Storage;
using Microsoft.Extensions.Logging;

namespace AutoCast.Application.Metadata;

/// <summary>
/// The <see cref="IWorkflowStepHandler"/> for <see cref="MetadataWorkflowStepKeys.GenerateMetadata"/>
/// (TASK-META-03): calls the configured <see cref="ILLMProvider"/> to produce structured publication
/// metadata for the production's current ready script, re-validates the returned
/// <see cref="PublicationMetadataArtifact"/> at the trust boundary, and persists it as a new,
/// additive <c>PublicationMetadata</c> version - title candidates (all of them, per FR-META-04) plus
/// the selected title - and the canonical <c>metadata.json</c> via <see cref="IArtifactStorage"/>.
/// </summary>
/// <remarks>
/// <para>
/// <b>Identifier remapping.</b> The provider assigns its own ephemeral <see cref="Guid"/> to each
/// generated <see cref="TitleCandidateArtifact"/> (never a hallucinated one, matching
/// <c>AzureOpenAiLlmProvider</c>'s existing convention for script sections). Those identifiers are
/// not what gets persisted: <see cref="Production.AddTitleCandidate"/> assigns each domain
/// <c>TitleCandidate</c> its own <see cref="Guid"/>, so this handler maps the provider's selected
/// candidate to its corresponding freshly-created domain candidate (by list position, since both
/// sequences are built by iterating the same ordered <see cref="PublicationMetadataArtifact.TitleCandidates"/>
/// list) before calling <see cref="Production.SelectTitleCandidate"/>, then reconstructs the
/// canonical artifact from the persisted domain state (<see cref="MetadataArtifactReconstruction.ToArtifact"/>)
/// so <c>metadata.json</c> always carries the durable, domain-assigned identifiers.
/// </para>
/// <para>
/// <b>No chapters here (TASK-META-05).</b> This handler never populates
/// <c>PublicationMetadata.Chapters</c>: chapters require the actual validated final-video duration,
/// which does not yet exist when metadata is first generated. <c>GenerateChaptersJob</c> adds them to
/// this same version later, additively - <see cref="Production.MarkMetadataReady"/>'s underlying
/// <c>PublicationMetadata.ValidateReady()</c> check does not require any chapters to exist, so calling
/// it here does not block a later chapter-adding pass.
/// </para>
/// <para>
/// <b>Versioning (FR-META-04, TASK-META-04).</b> Every run creates a brand-new
/// <c>PublicationMetadata</c> version (mirroring <c>GenerateScriptJob</c>); a retry never mutates a
/// prior version, keeping every generated title candidate and its selection auditable for later
/// title-style analytics (FR-ANALYTICS-04).
/// </para>
/// </remarks>
public sealed class GenerateMetadataJob(
    IWorkflowExecutionRepository workflowExecutionRepository,
    IChannelRepository channelRepository,
    ILLMProvider llmProvider,
    IArtifactStorage artifactStorage,
    IApprovalGateEvaluator approvalGateEvaluator,
    MetadataOptions options,
    TimeProvider timeProvider,
    ILogger<GenerateMetadataJob> logger) : IWorkflowStepHandler
{
    private static readonly TimeSpan CallTimeout = TimeSpan.FromSeconds(120);

    private readonly IWorkflowExecutionRepository _workflowExecutionRepository =
        workflowExecutionRepository ?? throw new ArgumentNullException(nameof(workflowExecutionRepository));

    private readonly IChannelRepository _channelRepository =
        channelRepository ?? throw new ArgumentNullException(nameof(channelRepository));

    private readonly ILLMProvider _llmProvider = llmProvider ?? throw new ArgumentNullException(nameof(llmProvider));
    private readonly IArtifactStorage _artifactStorage = artifactStorage ?? throw new ArgumentNullException(nameof(artifactStorage));

    private readonly IApprovalGateEvaluator _approvalGateEvaluator =
        approvalGateEvaluator ?? throw new ArgumentNullException(nameof(approvalGateEvaluator));
    private readonly MetadataOptions _options = options ?? throw new ArgumentNullException(nameof(options));
    private readonly TimeProvider _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
    private readonly ILogger<GenerateMetadataJob> _logger = logger ?? throw new ArgumentNullException(nameof(logger));

    /// <inheritdoc />
    public string StepKey => MetadataWorkflowStepKeys.GenerateMetadata;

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

        var previousVersionNumber = production.PublicationMetadataVersions
            .Select(metadata => metadata.VersionNumber)
            .DefaultIfEmpty(0)
            .Max();
        var versionNumber = previousVersionNumber + 1;

        var request = new MetadataGenerationRequest
        {
            Topic = production.ContentIdea.ToArtifact(),
            Script = script.ToArtifact(),
            Tone = channel.Profile.Tone,
            CallToActionGuidance = channel.Profile.CallToAction,
            TitleCandidateCount = _options.TitleCandidateCount,
            VersionNumber = versionNumber
        };

        var callOptions = ProviderCallOptions.Create(CallTimeout, message.WorkflowStepId);
        var outcome = await _llmProvider.GenerateMetadataAsync(request, callOptions, cancellationToken).ConfigureAwait(false);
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
            return Failed(message.WorkflowStepId, $"The language model provider returned invalid publication metadata: {ex.Message}");
        }

        var now = _timeProvider.GetUtcNow();
        PublicationMetadata metadata;
        try
        {
            metadata = production.AddPublicationMetadata(
                artifact.Description,
                artifact.Tags,
                artifact.Hashtags,
                artifact.ThumbnailPrompt,
                artifact.PlaylistRecommendation,
                artifact.PinnedCommentDraft,
                artifact.ShortDescription,
                artifact.SocialPromotionText,
                now);

            Guid? selectedDomainCandidateId = null;
            foreach (var candidateArtifact in artifact.TitleCandidates)
            {
                var domainCandidate = production.AddTitleCandidate(metadata.Id, candidateArtifact.Title, candidateArtifact.Style, now);
                if (candidateArtifact.Id == artifact.SelectedTitleCandidateId)
                {
                    selectedDomainCandidateId = domainCandidate.Id;
                }
            }

            if (selectedDomainCandidateId is null)
            {
                return Failed(message.WorkflowStepId, "The selected title candidate could not be mapped to a persisted title candidate.");
            }

            production.SelectTitleCandidate(metadata.Id, selectedDomainCandidateId.Value, now);
            production.MarkMetadataReady(metadata.Id, now);

            // TASK-APPROVAL-03: this new version supersedes the previous one. If a Metadata-gate
            // approval was ever requested for that prior version (pending or already approved), it
            // must not be able to unblock this new version - defensive, since no known orchestration
            // in this codebase re-runs this handler for a production already past a granted
            // Metadata-gate approval, but the invalidation itself is a safe no-op when nothing
            // matches.
            if (previousVersionNumber > 0)
            {
                production.InvalidateApprovals(
                    ApprovalGate.Metadata,
                    previousVersionNumber,
                    channel.OwnerUserId,
                    "Superseded by a newly generated publication metadata version.",
                    now);
            }
        }
        catch (DomainRuleViolationException ex)
        {
            return Failed(message.WorkflowStepId, $"The generated publication metadata failed domain validation: {ex.Message}");
        }
        catch (ArgumentException ex)
        {
            return Failed(message.WorkflowStepId, $"The generated publication metadata failed domain validation: {ex.Message}");
        }

        var canonicalArtifact = metadata.ToArtifact();
        var canonicalPath = ProductionAssetPathBuilder.Build(
            production.ChannelId, production.Id, ProductionAssetKind.PublicationMetadata, metadata.VersionNumber);
        var persistOutcome = await _artifactStorage.PersistAsync(canonicalPath, canonicalArtifact, callOptions, cancellationToken)
            .ConfigureAwait(false);
        if (!persistOutcome.IsSuccess)
        {
            return ProviderOutcome<WorkflowStageEffectResult>.Failed(persistOutcome.Failure!);
        }

        var persisted = persistOutcome.Value!;
        ProductionAsset asset;
        try
        {
            asset = production.AddAsset(
                ProductionAssetKind.PublicationMetadata,
                canonicalPath,
                "application/json",
                persisted.SizeBytes,
                persisted.Sha256Checksum,
                message.WorkflowStepId,
                metadata.VersionNumber,
                replacesAssetId: null,
                sceneId: null,
                now);
        }
        catch (DomainRuleViolationException ex)
        {
            return Failed(message.WorkflowStepId, $"The persisted metadata asset failed domain validation: {ex.Message}");
        }

        _logger.LogInformation(
            "Persisted publication metadata version {VersionNumber} ({MetadataId}) with {TitleCandidateCount} title candidates for production {ProductionId} from provider {ProviderName} (prompt {PromptVersion}).",
            metadata.VersionNumber,
            metadata.Id,
            artifact.TitleCandidates.Count,
            production.Id,
            AzureOpenAiLlmProvider.ProviderName,
            AzureOpenAiLlmProvider.MetadataPromptVersion);

        // TASK-APPROVAL-01: the Metadata gate is evaluated once the canonical metadata artifact is
        // fully persisted (domain + blob storage), so a paused reviewer sees exactly what would
        // otherwise be uploaded. In Full Auto, or with the Metadata gate off in Review Mode (DISC-03's
        // default), this is a no-op and the stage proceeds exactly as it always has.
        var pausedForApproval = StageApprovalGate.RequestIfRequired(
            _approvalGateEvaluator,
            production,
            channel.Profile,
            message.WorkflowExecutionId,
            message.WorkflowStepId,
            ApprovalGate.Metadata,
            metadata.VersionNumber,
            channel.OwnerUserId,
            now);

        return ProviderOutcome<WorkflowStageEffectResult>.Success(
            new WorkflowStageEffectResult(asset.Id, PausedForApproval: pausedForApproval));
    }

    private static ProviderOutcome<WorkflowStageEffectResult> Failed(Guid correlationId, string message) =>
        ProviderOutcome<WorkflowStageEffectResult>.Failed(ProviderFailure.Create(
            ProviderFailureCategory.Validation,
            "GenerateMetadataJob",
            message,
            correlationId,
            DateTimeOffset.UtcNow));
}
