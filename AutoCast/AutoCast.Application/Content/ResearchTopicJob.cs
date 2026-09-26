using AutoCast.Application.Abstractions;
using AutoCast.Application.Workflow;
using AutoCast.Domain.Artifacts;
using AutoCast.Domain.Common;
using AutoCast.Providers.Common;
using AutoCast.Providers.Llm;
using Microsoft.Extensions.Logging;

namespace AutoCast.Application.Content;

/// <summary>
/// The <see cref="IWorkflowStepHandler"/> for <see cref="ContentWorkflowStepKeys.ResearchTopic"/>
/// (TASK-CONTENT-02): builds a <see cref="ResearchRequest"/> from the production's accepted topic
/// and the owning channel's trusted sources, calls the configured <see cref="IResearchProvider"/>,
/// and persists a successful, sufficiently-sourced result as a new <c>ResearchDocument</c> version
/// linked to the production. Follows the same load-authorize/build-request/call-provider/
/// re-validate-at-the-trust-boundary/persist shape as <c>TopicGenerationService</c>.
/// </summary>
/// <remarks>
/// <see cref="ResearchArtifact.Validate"/> already enforces the artifact-level contract (every
/// claim cites an existing source, at least one source and one claim). Two further invariants are
/// enforced only by the persisted <c>ResearchDocument.MarkReady</c> domain guard - at least one
/// counterargument, and every source carrying at least one fact/statistic/quote - so this handler
/// checks both explicitly <em>before</em> writing anything to the production, rather than partially
/// adding a research document and only then discovering it cannot be marked ready. This keeps a
/// rejected research result from ever becoming a silently-accepted partial write: on any validation
/// failure this handler returns without having mutated the production at all.
/// </remarks>
public sealed class ResearchTopicJob(
    IWorkflowExecutionRepository workflowExecutionRepository,
    IChannelRepository channelRepository,
    IResearchProvider researchProvider,
    TimeProvider timeProvider,
    ILogger<ResearchTopicJob> logger) : IWorkflowStepHandler
{
    private static readonly TimeSpan CallTimeout = TimeSpan.FromSeconds(90);

    private readonly IWorkflowExecutionRepository _workflowExecutionRepository =
        workflowExecutionRepository ?? throw new ArgumentNullException(nameof(workflowExecutionRepository));

    private readonly IChannelRepository _channelRepository =
        channelRepository ?? throw new ArgumentNullException(nameof(channelRepository));

    private readonly IResearchProvider _researchProvider =
        researchProvider ?? throw new ArgumentNullException(nameof(researchProvider));

    private readonly TimeProvider _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
    private readonly ILogger<ResearchTopicJob> _logger = logger ?? throw new ArgumentNullException(nameof(logger));

    /// <inheritdoc />
    public string StepKey => ContentWorkflowStepKeys.ResearchTopic;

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

        var versionNumber = production.ResearchDocuments.Count == 0
            ? 1
            : production.ResearchDocuments.Max(document => document.VersionNumber) + 1;

        var request = new ResearchRequest
        {
            Topic = production.ContentIdea.ToArtifact(),
            TrustedSources = channel.Strategy.TrustedSourceNames.ToArray(),
            VersionNumber = versionNumber
        };

        var options = ProviderCallOptions.Create(CallTimeout, message.WorkflowStepId);
        var outcome = await _researchProvider.ResearchTopicAsync(request, options, cancellationToken).ConfigureAwait(false);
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
            return Failed(options, $"The research provider returned an invalid research document: {ex.Message}");
        }

        if (artifact.Counterarguments.Count == 0)
        {
            return Failed(options, "The research provider omitted required counterarguments.");
        }

        if (artifact.Sources.Any(source => source.Facts.Count == 0 && source.Statistics.Count == 0 && source.Quotes.Count == 0))
        {
            return Failed(options, "The research provider returned a source with no facts, statistics, or quotes.");
        }

        var now = _timeProvider.GetUtcNow();
        try
        {
            var document = production.AddResearchDocument(artifact.Summary, now);

            var persistedSourceIdsByArtifactId = new Dictionary<Guid, Guid>();
            foreach (var source in artifact.Sources)
            {
                var persisted = production.AddResearchSource(
                    document.Id,
                    source.Url,
                    source.Title,
                    source.Publisher,
                    source.PublishedOn,
                    source.Author,
                    source.Facts,
                    source.Statistics,
                    source.Quotes,
                    now);
                persistedSourceIdsByArtifactId[source.Id] = persisted.Id;
            }

            foreach (var claim in artifact.Claims)
            {
                var persistedSourceIds = claim.SourceIds.Select(id => persistedSourceIdsByArtifactId[id]);
                production.AddResearchClaim(document.Id, claim.Text, persistedSourceIds, now);
            }

            foreach (var counterargument in artifact.Counterarguments)
            {
                production.AddResearchCounterargument(document.Id, counterargument, now);
            }

            production.MarkResearchReady(document.Id, now);
        }
        catch (DomainRuleViolationException ex)
        {
            _logger.LogWarning(
                ex, "Research document for production {ProductionId} failed domain validation after provider success.", production.Id);
            return Failed(options, $"The research document failed domain validation: {ex.Message}");
        }

        _logger.LogInformation(
            "Persisted research document version {VersionNumber} for production {ProductionId} from provider {ProviderName} (prompt {PromptVersion}).",
            versionNumber,
            production.Id,
            artifact.Provenance?.ProviderName,
            artifact.Provenance?.PromptVersion);

        // No canonical research.json is written to Blob Storage here: that storage integration
        // (AGENTS.md Development Order #10) has not been implemented yet in this codebase, so this
        // stage produces no ProductionAsset. Wiring blob persistence later is additive to this
        // method, not a redesign of it.
        return ProviderOutcome<WorkflowStageEffectResult>.Success(new WorkflowStageEffectResult(null));
    }

    private static ProviderOutcome<WorkflowStageEffectResult> Failed(ProviderCallOptions options, string message) =>
        ProviderOutcome<WorkflowStageEffectResult>.Failed(ProviderFailure.Create(
            ProviderFailureCategory.Validation,
            "ResearchTopicJob",
            message,
            options.CorrelationId,
            DateTimeOffset.UtcNow));
}
