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
/// The <see cref="IWorkflowStepHandler"/> for <see cref="ContentWorkflowStepKeys.ReviewScript"/>
/// (TASK-CONTENT-05, TASK-CONTENT-07): performs the second, independent AI review pass over the
/// production's current script version, then layers two deterministic, DISC-02-specified checks the
/// review provider cannot perform itself - narration-duration tolerance and hook repetition against
/// the channel's recent scripts - before applying the exact DISC-02 disposition mapping
/// (<see cref="ReviewDispositionMapper"/>) to the combined set of findings. A script only ever
/// becomes <c>Ready</c> when the resulting disposition is <see cref="ReviewDisposition.Pass"/> or
/// <see cref="ReviewDisposition.Overridden"/>; any other disposition still persists the review (so a
/// failed pass is diagnosable, not silently dropped) but returns a failed outcome, which
/// <see cref="WorkflowStepExecutor"/> turns into a non-retryable step failure - the state machine
/// itself blocks the production from ever reaching <c>Rendering</c> on a failed review, per
/// <c>Production.EnsureWorkCanContinue</c>/<c>Script.MarkReady</c>.
/// </summary>
/// <remarks>
/// Both deterministic checks add their exact computed numbers into the finding's persisted
/// <see cref="ReviewFindingDraft.Description"/> (estimated duration/target/tolerance; hook
/// similarity/threshold), so the estimate is visible on the persisted <c>ScriptReview</c> itself,
/// not just an ephemeral log line (TASK-CONTENT-07).
/// </remarks>
public sealed class ReviewScriptJob(
    IWorkflowExecutionRepository workflowExecutionRepository,
    IChannelRepository channelRepository,
    ILLMProvider llmProvider,
    IApprovalGateEvaluator approvalGateEvaluator,
    ContentQualityOptions qualityOptions,
    TimeProvider timeProvider,
    ILogger<ReviewScriptJob> logger) : IWorkflowStepHandler
{
    private static readonly TimeSpan CallTimeout = TimeSpan.FromSeconds(120);

    private readonly IWorkflowExecutionRepository _workflowExecutionRepository =
        workflowExecutionRepository ?? throw new ArgumentNullException(nameof(workflowExecutionRepository));

    private readonly IChannelRepository _channelRepository =
        channelRepository ?? throw new ArgumentNullException(nameof(channelRepository));

    private readonly ILLMProvider _llmProvider = llmProvider ?? throw new ArgumentNullException(nameof(llmProvider));

    private readonly IApprovalGateEvaluator _approvalGateEvaluator =
        approvalGateEvaluator ?? throw new ArgumentNullException(nameof(approvalGateEvaluator));

    private readonly ContentQualityOptions _qualityOptions =
        qualityOptions ?? throw new ArgumentNullException(nameof(qualityOptions));

    private readonly TimeProvider _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
    private readonly ILogger<ReviewScriptJob> _logger = logger ?? throw new ArgumentNullException(nameof(logger));

    /// <inheritdoc />
    public string StepKey => ContentWorkflowStepKeys.ReviewScript;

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

        var script = production.Scripts.OrderByDescending(candidate => candidate.VersionNumber).FirstOrDefault();
        if (script is null)
        {
            return Failed(message.WorkflowStepId, "No script version exists to review yet.");
        }

        if (script.Status == ScriptStatus.Ready)
        {
            // Idempotent no-op: a redelivered/re-triggered attempt after this script version was
            // already made ready must not attempt (and fail) a second review of it.
            _logger.LogInformation(
                "Script {ScriptId} for production {ProductionId} is already ready; skipping review.", script.Id, production.Id);
            return ProviderOutcome<WorkflowStageEffectResult>.Success(new WorkflowStageEffectResult(null));
        }

        var research = production.ResearchDocuments
            .Where(document => document.Status == ResearchDocumentStatus.Ready)
            .OrderByDescending(document => document.VersionNumber)
            .FirstOrDefault();
        if (research is null)
        {
            return Failed(message.WorkflowStepId, "No ready research document exists for this production yet.");
        }

        var recentHooks = channel.Productions
            .SelectMany(candidate => candidate.Scripts)
            .Where(candidate => candidate.Id != script.Id)
            .OrderByDescending(candidate => candidate.CreatedAtUtc)
            .Take(_qualityOptions.RepetitionHookHistoryCount)
            .Select(candidate => candidate.Hook)
            .ToArray();

        var request = new ScriptReviewRequest
        {
            Script = script.ToArtifact(),
            Research = research.ToArtifact(),
            PreviousScriptHooks = recentHooks,
            ReviewNumber = script.Reviews.Count + 1
        };

        var options = ProviderCallOptions.Create(CallTimeout, message.WorkflowStepId);
        var outcome = await _llmProvider.ReviewScriptAsync(request, options, cancellationToken).ConfigureAwait(false);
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
            return Failed(message.WorkflowStepId, $"The review provider returned an invalid review: {ex.Message}");
        }

        var findings = artifact.Findings
            .Select(finding => new ReviewFindingDraft(
                finding.ScriptSectionId, finding.Severity, finding.Disposition, finding.Description, finding.RecommendedCorrection))
            .ToList();

        AppendRepetitionFindingIfNeeded(script.Hook, recentHooks, findings);
        AppendDurationFindingIfNeeded(script, channel.Profile.TargetDurationMinutes * 60, findings);

        var disposition = ReviewDispositionMapper.Compute(
            findings.Select(finding => finding.Severity), _qualityOptions.MaxMediumFindingsBeforeRevision);
        var reviewer = artifact.Provenance?.ProviderName is { } providerName
            ? $"{providerName} (automated review)"
            : "Automated review";
        var now = _timeProvider.GetUtcNow();

        try
        {
            production.RecordScriptReview(script.Id, disposition, reviewer, findings, now);
        }
        catch (DomainRuleViolationException ex)
        {
            return Failed(message.WorkflowStepId, $"The script review failed domain validation: {ex.Message}");
        }

        _logger.LogInformation(
            "Recorded script review {ReviewNumber} for script {ScriptId} (production {ProductionId}) from provider {ProviderName} " +
            "(prompt {PromptVersion}): disposition {Disposition}, {FindingCount} finding(s).",
            request.ReviewNumber,
            script.Id,
            production.Id,
            artifact.Provenance?.ProviderName,
            artifact.Provenance?.PromptVersion,
            disposition,
            findings.Count);

        if (disposition is ReviewDisposition.Pass or ReviewDisposition.Overridden)
        {
            production.MarkScriptReady(script.Id, now);

            // TASK-APPROVAL-01: the Script gate is evaluated right where the script's artifact is
            // decided to be ready, before this step's completion lets the (future) orchestration
            // move on to rendering. In Full Auto, or with the Script gate off in Review Mode, this
            // is a no-op and the stage proceeds exactly as it always has.
            var pausedForApproval = StageApprovalGate.RequestIfRequired(
                _approvalGateEvaluator,
                production,
                channel.Profile,
                message.WorkflowExecutionId,
                message.WorkflowStepId,
                ApprovalGate.Script,
                script.VersionNumber,
                channel.OwnerUserId,
                now);

            return ProviderOutcome<WorkflowStageEffectResult>.Success(
                new WorkflowStageEffectResult(null, PausedForApproval: pausedForApproval));
        }

        // The review is already persisted above (findings and disposition), so this failure is
        // diagnosable without re-running anything. Automatically routing a NeedsRevision/Reject
        // outcome to a fresh "generate-script" attempt would require a cross-stage orchestrator
        // that does not exist yet in this codebase (see the assumption recorded in this job's
        // commit message) - a non-retryable failure here correctly keeps the state machine from
        // ever advancing this production to Rendering on a failed review.
        return Failed(
            message.WorkflowStepId,
            $"Script version {script.VersionNumber} review disposition is {disposition} ({findings.Count} finding(s)).");
    }

    private void AppendRepetitionFindingIfNeeded(
        string candidateHook, IReadOnlyList<string> recentHooks, List<ReviewFindingDraft> findings)
    {
        foreach (var priorHook in recentHooks)
        {
            var similarity = HookSimilarity.Jaccard(candidateHook, priorHook);
            if (similarity > _qualityOptions.RepetitionJaccardThreshold)
            {
                findings.Add(new ReviewFindingDraft(
                    null,
                    ReviewFindingSeverity.High,
                    ReviewFindingDisposition.Open,
                    $"Repetition risk: the hook is {similarity:P0} similar to a prior script's hook (\"{priorHook}\"), " +
                    $"above the {_qualityOptions.RepetitionJaccardThreshold:P0} threshold (DISC-02).",
                    "Rewrite the hook so it is meaningfully different from the channel's recent hooks."));
                return;
            }
        }
    }

    private void AppendDurationFindingIfNeeded(Script script, int targetDurationSeconds, List<ReviewFindingDraft> findings)
    {
        var totalWords = CountWords(script.Hook) + CountWords(script.Intro) + CountWords(script.Conclusion) +
            CountWords(script.CallToAction) + script.Sections.Sum(section => CountWords(section.Narration));
        var estimatedSeconds = (int)Math.Ceiling(totalWords / _qualityOptions.NarrationWordsPerSecond);
        var lowerBound = targetDurationSeconds * (1 - _qualityOptions.DurationTolerance);
        var upperBound = targetDurationSeconds * (1 + _qualityOptions.DurationTolerance);

        if (estimatedSeconds >= lowerBound && estimatedSeconds <= upperBound)
        {
            return;
        }

        var direction = estimatedSeconds < lowerBound ? "too short" : "too long";
        findings.Add(new ReviewFindingDraft(
            null,
            ReviewFindingSeverity.High,
            ReviewFindingDisposition.Open,
            $"Estimated narration duration is {estimatedSeconds}s ({totalWords} words at {_qualityOptions.NarrationWordsPerSecond} wps), " +
            $"{direction} for the target {targetDurationSeconds}s +/-{_qualityOptions.DurationTolerance:P0} tolerance (DISC-02).",
            direction == "too short"
                ? "Expand the narration with additional research-grounded detail to reach the target duration."
                : "Tighten the narration to fit within the target duration."));
    }

    private static int CountWords(string text) =>
        text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length;

    private static ProviderOutcome<WorkflowStageEffectResult> Failed(Guid correlationId, string message) =>
        ProviderOutcome<WorkflowStageEffectResult>.Failed(ProviderFailure.Create(
            ProviderFailureCategory.Validation,
            "ReviewScriptJob",
            message,
            correlationId,
            DateTimeOffset.UtcNow));
}
