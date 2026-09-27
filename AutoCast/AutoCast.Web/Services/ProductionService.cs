namespace AutoCast.Web.Services;

using AutoCast.Application.Abstractions;
using AutoCast.Application.Workflow;
using AutoCast.Web.Models;
using MudBlazor;
using DomainProduction = AutoCast.Domain.Productions.Production;
using DomainWorkflowStep = AutoCast.Domain.Productions.WorkflowStep;

/// <summary>
/// Implementation of <see cref="IProductionService"/>. The dashboard-facing members
/// (productions list, approvals, provider health, and so on) return in-memory sample data
/// matching the AutoCast architecture specification. The workflow-history and action members
/// (<see cref="GetWorkflowStepHistoryAsync"/>, <see cref="RetryWorkflowStepAsync"/>,
/// <see cref="DecideWorkflowApprovalAsync"/>) instead read and write the real, persisted
/// <c>Production</c> aggregate via <see cref="IWorkflowExecutionRepository"/> and the EPIC-WF
/// TASK-WF-07/TASK-WF-08 application services, so they reflect durable state
/// (EPIC-WF TASK-WF-09).
/// </summary>
public class ProductionService : IProductionService
{
    private readonly List<ProductionItem> _productions = [];
    private readonly List<ApprovalRequest> _approvals = [];
    private ChannelSummary _channel = new();
    private readonly List<ProviderHealth> _providers = [];
    private readonly Lock _lock = new();
    private readonly IWorkflowExecutionRepository _workflowExecutionRepository;
    private readonly IWorkflowStepRetryCommand _workflowStepRetryCommand;
    private readonly IApprovalGateService _approvalGateService;
    private readonly IChannelRepository _channelRepository;

    /// <summary>
    /// Initializes a new instance of <see cref="ProductionService"/> with sample pipeline data
    /// and the durable-workflow services backing the persisted step history and actions.
    /// </summary>
    /// <param name="workflowExecutionRepository">Loads the persisted workflow step history.</param>
    /// <param name="workflowStepRetryCommand">Retries a failed, retryable workflow step.</param>
    /// <param name="approvalGateService">Records approval decisions for waiting workflow steps.</param>
    /// <param name="channelRepository">Resolves channel ownership for read-only authorization checks.</param>
    public ProductionService(
        IWorkflowExecutionRepository workflowExecutionRepository,
        IWorkflowStepRetryCommand workflowStepRetryCommand,
        IApprovalGateService approvalGateService,
        IChannelRepository channelRepository)
    {
        ArgumentNullException.ThrowIfNull(workflowExecutionRepository);
        ArgumentNullException.ThrowIfNull(workflowStepRetryCommand);
        ArgumentNullException.ThrowIfNull(approvalGateService);
        ArgumentNullException.ThrowIfNull(channelRepository);

        _workflowExecutionRepository = workflowExecutionRepository;
        _workflowStepRetryCommand = workflowStepRetryCommand;
        _approvalGateService = approvalGateService;
        _channelRepository = channelRepository;
        InitializeSampleData();
    }

    /// <inheritdoc/>
    public Task<DashboardMetrics> GetDashboardMetricsAsync(CancellationToken cancellationToken = default)
    {
        lock (_lock)
        {
            var metrics = new DashboardMetrics
            {
                ActiveProductionsCount = _productions.Count(p => p.CurrentState.IsActive()),
                PendingApprovalsCount = _approvals.Count(a => a.Status == "Pending"),
                WeeklyPublishedCount = 3,
                WeeklyGoalCount = 3,
                SuccessRatePercent = 98.4,
                TotalViews = 158420,
                WatchTimeHours = 9640.8,
                AverageRetentionPercent = 56.4
            };
            return Task.FromResult(metrics);
        }
    }

    /// <inheritdoc/>
    public Task<ChannelSummary> GetChannelSummaryAsync(CancellationToken cancellationToken = default)
    {
        lock (_lock)
        {
            return Task.FromResult(_channel);
        }
    }

    /// <inheritdoc/>
    public Task<IReadOnlyList<ProductionItem>> GetProductionsAsync(ProductionState? filterState = null, CancellationToken cancellationToken = default)
    {
        lock (_lock)
        {
            IEnumerable<ProductionItem> query = _productions;
            if (filterState.HasValue)
            {
                query = query.Where(p => p.CurrentState == filterState.Value);
            }

            return Task.FromResult<IReadOnlyList<ProductionItem>>(query.OrderByDescending(p => p.UpdatedAtUtc).ToList());
        }
    }

    /// <inheritdoc/>
    public Task<ProductionItem?> GetProductionByIdAsync(Guid id, CancellationToken cancellationToken = default)
    {
        lock (_lock)
        {
            var item = _productions.FirstOrDefault(p => p.Id == id);
            return Task.FromResult(item);
        }
    }

    /// <inheritdoc/>
    public Task<IReadOnlyList<ApprovalRequest>> GetApprovalRequestsAsync(CancellationToken cancellationToken = default)
    {
        lock (_lock)
        {
            return Task.FromResult<IReadOnlyList<ApprovalRequest>>(_approvals.OrderByDescending(a => a.CreatedAtUtc).ToList());
        }
    }

    /// <inheritdoc/>
    public async Task<IReadOnlyList<PendingApprovalModel>> GetPendingApprovalsAsync(
        string actorUserId, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(actorUserId);

        var channel = await _channelRepository.FindByOwnerAsync(actorUserId, cancellationToken).ConfigureAwait(false);
        if (channel is null)
        {
            return [];
        }

        var pausedProductionIds = channel.Productions
            .Where(candidate => candidate.State == Domain.Enums.ProductionState.WaitingForApproval)
            .Select(candidate => candidate.Id)
            .ToArray();

        var models = new List<PendingApprovalModel>(pausedProductionIds.Length);
        foreach (var productionId in pausedProductionIds)
        {
            // Reload each paused production through the workflow-execution repository (rather than
            // the shallow Production row Channel.Productions gave us) for its full graph - scripts,
            // reviews and findings, video renders and validation findings, and approvals - the same
            // deep load every other real (non-prototype) read in this class already relies on.
            var production = await _workflowExecutionRepository
                .FindByProductionIdAsync(productionId, cancellationToken)
                .ConfigureAwait(false);
            if (production is null || production.PendingApprovalId is not { } pendingApprovalId)
            {
                continue;
            }

            var approval = production.Approvals.SingleOrDefault(candidate => candidate.Id == pendingApprovalId);
            if (approval is null)
            {
                continue;
            }

            models.Add(BuildPendingApprovalModel(production, approval));
        }

        return models.OrderBy(model => model.RequestedAtUtc).ToList();
    }

    private static PendingApprovalModel BuildPendingApprovalModel(DomainProduction production, Domain.Productions.Approval approval)
    {
        var pendingStepId = production.PendingApprovalWorkflowStepId;
        var execution = production.WorkflowExecutions
            .SingleOrDefault(candidate => candidate.Steps.Any(step => step.Id == pendingStepId));
        var step = execution?.Steps.SingleOrDefault(candidate => candidate.Id == pendingStepId);

        var (whyNeeded, findings, scriptHook) = approval.Gate switch
        {
            Domain.Enums.ApprovalGate.Script => DescribeScriptGate(production, approval),
            Domain.Enums.ApprovalGate.Video => DescribeVideoGate(production, approval),
            Domain.Enums.ApprovalGate.Metadata => DescribeMetadataGate(production, approval),
            _ => ("The Topic gate is enabled for this channel; the idea must be approved before research begins.",
                (IReadOnlyList<ApprovalContextFinding>)[], null),
        };

        return new PendingApprovalModel
        {
            ApprovalId = approval.Id,
            ProductionId = production.Id,
            WorkflowExecutionId = execution?.Id ?? Guid.Empty,
            WorkflowStepId = step?.Id ?? Guid.Empty,
            ProductionTitle = production.ContentIdea.Topic,
            Gate = approval.Gate.ToString(),
            ArtifactVersion = approval.ArtifactVersion,
            RequestedAtUtc = approval.RequestedAtUtc.UtcDateTime,
            WhyApprovalIsNeeded = whyNeeded,
            ContextFindings = findings,
            ScriptHookPreview = scriptHook
        };
    }

    private static (string WhyNeeded, IReadOnlyList<ApprovalContextFinding> Findings, string? ScriptHook) DescribeScriptGate(
        DomainProduction production, Domain.Productions.Approval approval)
    {
        const string whyNeeded = "The Script gate is enabled for this channel; a human must review the script before rendering begins.";
        var script = production.Scripts.SingleOrDefault(candidate => candidate.VersionNumber == approval.ArtifactVersion);
        if (script is null)
        {
            return (whyNeeded, [], null);
        }

        var latestReview = script.Reviews.OrderByDescending(review => review.ReviewNumber).FirstOrDefault();
        var findings = latestReview is null
            ? (IReadOnlyList<ApprovalContextFinding>)[]
            : latestReview.FindingEntries
                .Select(finding => new ApprovalContextFinding(finding.Severity.ToString(), finding.Description))
                .ToArray();

        return (whyNeeded, findings, script.Hook);
    }

    private static (string WhyNeeded, IReadOnlyList<ApprovalContextFinding> Findings, string? ScriptHook) DescribeVideoGate(
        DomainProduction production, Domain.Productions.Approval approval)
    {
        const string whyNeeded = "The Video gate is enabled for this channel; a human must review the assembled video before metadata generation begins.";
        var render = production.VideoRenders.SingleOrDefault(candidate => candidate.VersionNumber == approval.ArtifactVersion);
        var findings = render is null
            ? (IReadOnlyList<ApprovalContextFinding>)[]
            : render.ValidationFindings
                .Select(finding => new ApprovalContextFinding(finding.Kind.ToString(), finding.Message))
                .ToArray();

        return (whyNeeded, findings, null);
    }

    private static (string WhyNeeded, IReadOnlyList<ApprovalContextFinding> Findings, string? ScriptHook) DescribeMetadataGate(
        DomainProduction production, Domain.Productions.Approval approval)
    {
        const string whyNeeded = "The Metadata gate is enabled for this channel; a human must review the generated title, description and tags before upload.";
        var metadata = production.PublicationMetadataVersions.SingleOrDefault(candidate => candidate.VersionNumber == approval.ArtifactVersion);
        var findings = metadata is null
            ? (IReadOnlyList<ApprovalContextFinding>)[]
            : (IReadOnlyList<ApprovalContextFinding>)
              [
                  new ApprovalContextFinding("Description", metadata.Description),
                  new ApprovalContextFinding(
                      "Selected title",
                      metadata.TitleCandidates.SingleOrDefault(candidate => candidate.Id == metadata.SelectedTitleCandidateId)?.Title
                          ?? "(no title selected)")
              ];

        return (whyNeeded, findings, null);
    }

    /// <inheritdoc/>
    public Task<IReadOnlyList<ProviderHealth>> GetProviderHealthAsync(CancellationToken cancellationToken = default)
    {
        lock (_lock)
        {
            return Task.FromResult<IReadOnlyList<ProviderHealth>>(_providers.ToList());
        }
    }

    /// <inheritdoc/>
    public Task<bool> ApproveRequestAsync(Guid approvalId, string? notes = null, CancellationToken cancellationToken = default)
    {
        lock (_lock)
        {
            var approval = _approvals.FirstOrDefault(a => a.Id == approvalId);
            if (approval is null) return Task.FromResult(false);

            approval.Status = "Approved";
            approval.ReviewerNotes = notes ?? "Approved by operator";

            var production = _productions.FirstOrDefault(p => p.Id == approval.ProductionId);
            if (production is not null)
            {
                production.RequiresApproval = false;
                production.ApprovalType = null;

                // Advance to next stage according to state machine
                if (production.CurrentState == ProductionState.ScriptReview)
                {
                    production.CurrentState = ProductionState.ScriptReady;
                    production.CurrentJobName = "GenerateAudioJob";
                    production.ProgressPercentage = 45;
                }
                else if (production.CurrentState == ProductionState.VideoReady)
                {
                    production.CurrentState = ProductionState.MetadataReady;
                    production.CurrentJobName = "GenerateMetadataJob";
                    production.ProgressPercentage = 75;
                }

                production.UpdatedAtUtc = DateTime.UtcNow;
            }

            return Task.FromResult(true);
        }
    }

    /// <inheritdoc/>
    public Task<bool> RejectRequestAsync(Guid approvalId, string reason, bool regenerate, CancellationToken cancellationToken = default)
    {
        lock (_lock)
        {
            var approval = _approvals.FirstOrDefault(a => a.Id == approvalId);
            if (approval is null) return Task.FromResult(false);

            approval.Status = "Rejected";
            approval.ReviewerNotes = reason;

            var production = _productions.FirstOrDefault(p => p.Id == approval.ProductionId);
            if (production is not null)
            {
                production.RequiresApproval = false;
                if (regenerate)
                {
                    if (production.CurrentState == ProductionState.ScriptReview)
                    {
                        production.CurrentState = ProductionState.ScriptDraft;
                        production.CurrentJobName = "GenerateScriptJob (Regenerating with feedback)";
                    }
                }
                else
                {
                    production.CurrentState = ProductionState.Failed;
                    production.FailureReason = $"Rejected during review: {reason}";
                    production.IsRetryable = true;
                }
                production.UpdatedAtUtc = DateTime.UtcNow;
            }

            return Task.FromResult(true);
        }
    }

    /// <inheritdoc/>
    public Task<bool> RetryProductionStepAsync(Guid productionId, CancellationToken cancellationToken = default)
    {
        lock (_lock)
        {
            var production = _productions.FirstOrDefault(p => p.Id == productionId);
            if (production is null) return Task.FromResult(false);

            production.CurrentState = production.LastSuccessfulState;
            production.FailureReason = null;
            production.IsRetryable = false;
            production.CurrentJobName = "Retrying previous step...";
            production.UpdatedAtUtc = DateTime.UtcNow;
            return Task.FromResult(true);
        }
    }

    /// <inheritdoc/>
    public Task<bool> CancelProductionAsync(Guid productionId, CancellationToken cancellationToken = default)
    {
        lock (_lock)
        {
            var production = _productions.FirstOrDefault(p => p.Id == productionId);
            if (production is null) return Task.FromResult(false);

            production.CurrentState = ProductionState.Failed;
            production.FailureReason = "Cancelled by user operator";
            production.IsRetryable = false;
            production.CurrentJobName = "Cancelled";
            production.UpdatedAtUtc = DateTime.UtcNow;
            return Task.FromResult(true);
        }
    }

    /// <inheritdoc/>
    public Task<ProductionItem> TriggerNewProductionAsync(string topic, string angle, DateTime targetDate, CancellationToken cancellationToken = default)
    {
        lock (_lock)
        {
            var prod = new ProductionItem
            {
                Id = Guid.NewGuid(),
                ChannelId = _channel.Id,
                Title = topic,
                TopicAngle = angle,
                CurrentState = ProductionState.Researching,
                LastSuccessfulState = ProductionState.Idea,
                TargetPublishDateUtc = targetDate,
                CreatedAtUtc = DateTime.UtcNow,
                UpdatedAtUtc = DateTime.UtcNow,
                CurrentJobName = "ResearchTopicJob (Retrieving structured facts)",
                ProgressPercentage = 15,
                Steps =
                [
                    new WorkflowStepModel
                    {
                        StepOrder = 1,
                        StepName = "GenerateTopicJob",
                        Status = "Completed",
                        StartedAtUtc = DateTime.UtcNow.AddMinutes(-5),
                        CompletedAtUtc = DateTime.UtcNow.AddMinutes(-4),
                        ProviderName = "Anthropic Claude 3.7",
                        JobId = $"job_{Guid.NewGuid():N}"[..12]
                    },
                    new WorkflowStepModel
                    {
                        StepOrder = 2,
                        StepName = "ResearchTopicJob",
                        Status = "InProgress",
                        StartedAtUtc = DateTime.UtcNow.AddMinutes(-1),
                        ProviderName = "Tavily / Perplexity Research Provider",
                        JobId = $"job_{Guid.NewGuid():N}"[..12]
                    }
                ]
            };

            _productions.Insert(0, prod);
            return Task.FromResult(prod);
        }
    }

    /// <inheritdoc/>
    public Task<ApprovalMode> ToggleApprovalModeAsync(ApprovalMode newMode, CancellationToken cancellationToken = default)
    {
        lock (_lock)
        {
            _channel.ApprovalMode = newMode;
            return Task.FromResult(_channel.ApprovalMode);
        }
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<WorkflowStepModel>> GetWorkflowStepHistoryAsync(
        Guid productionId,
        string actorUserId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(actorUserId);

        var production = await _workflowExecutionRepository
            .FindByProductionIdAsync(productionId, cancellationToken)
            .ConfigureAwait(false);
        if (production is null)
        {
            throw new InvalidOperationException("The requested production was not found.");
        }

        await EnsureOwnerAsync(production.ChannelId, actorUserId, cancellationToken).ConfigureAwait(false);

        // A production may have more than one workflow execution over its lifetime (for
        // example, a manually restarted run); the most recently created one is the current,
        // actionable workflow whose history the UI should show.
        var execution = production.WorkflowExecutions
            .OrderByDescending(candidate => candidate.CreatedAtUtc)
            .FirstOrDefault();
        if (execution is null)
        {
            return [];
        }

        return execution.Steps
            .OrderBy(step => step.Key, StringComparer.Ordinal)
            .ThenBy(step => step.AttemptNumber)
            .Select(step => MapStepToModel(step, execution.Id, production))
            .ToList();
    }

    /// <inheritdoc />
    public async Task<WorkflowStepActionResult> RetryWorkflowStepAsync(
        Guid productionId,
        Guid workflowExecutionId,
        Guid stepId,
        string actorUserId,
        CancellationToken cancellationToken = default)
    {
        try
        {
            await _workflowStepRetryCommand
                .ExecuteAsync(productionId, workflowExecutionId, stepId, actorUserId, cancellationToken)
                .ConfigureAwait(false);
            return new WorkflowStepActionResult(true, "The step was resubmitted for processing.");
        }
        catch (WorkflowStepNotRetryableException ex)
        {
            return new WorkflowStepActionResult(false, ex.Message);
        }
        catch (ConcurrencyConflictException)
        {
            return new WorkflowStepActionResult(
                false,
                "This step was already retried or changed by another request. Refresh to see its current status.");
        }
        catch (UnauthorizedAccessException)
        {
            return new WorkflowStepActionResult(false, "You are not authorized to retry this step.");
        }
        catch (InvalidOperationException ex)
        {
            return new WorkflowStepActionResult(false, ex.Message);
        }
    }

    /// <inheritdoc />
    public async Task<WorkflowStepActionResult> DecideWorkflowApprovalAsync(
        Guid workflowExecutionId,
        Guid stepId,
        bool approved,
        string actorUserId,
        string? reason = null,
        CancellationToken cancellationToken = default,
        bool isRegenerationRequest = false)
    {
        try
        {
            // The decision idempotency key is derived from the step and decision so that the
            // same human decision replayed (double click, redelivered notification) is
            // recognized as a duplicate rather than applied twice (EPIC-WF TASK-WF-08).
            var decisionIdempotencyKey = $"{stepId:N}:{approved}";
            var result = await _approvalGateService
                .RecordDecisionAsync(
                    workflowExecutionId, stepId, approved, actorUserId, decisionIdempotencyKey, reason, cancellationToken,
                    isRegenerationRequest)
                .ConfigureAwait(false);

            return result.Outcome switch
            {
                ApprovalDecisionOutcome.Approved => new WorkflowStepActionResult(true, "The step was approved and resumed."),
                ApprovalDecisionOutcome.Rejected => new WorkflowStepActionResult(
                    true, isRegenerationRequest ? "Regeneration was requested; the step was marked failed." : "The step was rejected and marked failed."),
                _ => new WorkflowStepActionResult(
                    false,
                    "This step is no longer waiting for approval; it may already have been decided, retried, or cancelled."),
            };
        }
        catch (UnauthorizedAccessException)
        {
            // Matches ChannelService.LoadAuthorizedChannelAsync's indistinguishable pattern
            // (TASK-APPROVAL-02): a wrong actor and a step that simply doesn't exist must not be
            // told apart, or an unauthorized caller could probe for which step/execution ids are
            // real by comparing messages.
            return NotFoundOrNotAuthorizedResult;
        }
        catch (InvalidOperationException)
        {
            return NotFoundOrNotAuthorizedResult;
        }
    }

    private static readonly WorkflowStepActionResult NotFoundOrNotAuthorizedResult = new(
        false, "This step does not exist or you are not authorized to decide on it.");

    /// <inheritdoc />
    public async Task<IReadOnlyList<ResearchDocumentModel>> GetResearchDocumentsAsync(
        Guid productionId, string actorUserId, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(actorUserId);

        var production = await _workflowExecutionRepository
            .FindByProductionIdAsync(productionId, cancellationToken)
            .ConfigureAwait(false)
            ?? throw new InvalidOperationException("The requested production was not found.");

        await EnsureOwnerAsync(production.ChannelId, actorUserId, cancellationToken).ConfigureAwait(false);

        return production.ResearchDocuments
            .OrderByDescending(document => document.VersionNumber)
            .Select(MapResearchDocument)
            .ToList();
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<ScriptVersionModel>> GetScriptVersionsAsync(
        Guid productionId, string actorUserId, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(actorUserId);

        var production = await _workflowExecutionRepository
            .FindByProductionIdAsync(productionId, cancellationToken)
            .ConfigureAwait(false)
            ?? throw new InvalidOperationException("The requested production was not found.");

        await EnsureOwnerAsync(production.ChannelId, actorUserId, cancellationToken).ConfigureAwait(false);

        return production.Scripts
            .OrderByDescending(script => script.VersionNumber)
            .Select(MapScriptVersion)
            .ToList();
    }

    /// <inheritdoc />
    public async Task<ScriptRevisionResult> CreateScriptRevisionAsync(
        Guid productionId, string actorUserId, ScriptEditModel edit, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(actorUserId);
        ArgumentNullException.ThrowIfNull(edit);

        DomainProduction production;
        try
        {
            production = await _workflowExecutionRepository
                .FindByProductionIdAsync(productionId, cancellationToken)
                .ConfigureAwait(false)
                ?? throw new InvalidOperationException("The requested production was not found.");

            await EnsureOwnerAsync(production.ChannelId, actorUserId, cancellationToken).ConfigureAwait(false);

            var previousVersionNumber = production.Scripts
                .Select(existing => existing.VersionNumber)
                .DefaultIfEmpty(0)
                .Max();

            var sections = edit.Sections
                .OrderBy(section => section.Order)
                .Select(section => new Domain.Productions.ScriptSectionDraft(
                    section.Order, section.Title, section.Narration, section.VisualDirection));
            var now = DateTimeOffset.UtcNow;
            var script = production.AddScript(edit.Hook, edit.Intro, sections, edit.Conclusion, edit.CallToAction, now);

            // TASK-APPROVAL-03: this edit supersedes the previous script version. A pending or
            // already-granted Script-gate approval for that prior version must not be able to
            // unblock this new one - a safe no-op when no such approval exists (for example, a
            // channel with the Script gate off, or an edit to the very first script version).
            if (previousVersionNumber > 0)
            {
                production.InvalidateApprovals(
                    Domain.Enums.ApprovalGate.Script,
                    previousVersionNumber,
                    actorUserId,
                    "Superseded by a manually edited script revision.",
                    now);
            }

            await _workflowExecutionRepository.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            return new ScriptRevisionResult(true, $"Created script version {script.VersionNumber}.", script.VersionNumber);
        }
        catch (UnauthorizedAccessException)
        {
            return new ScriptRevisionResult(false, "You are not authorized to edit this production's script.");
        }
        catch (Domain.Common.DomainRuleViolationException ex)
        {
            return new ScriptRevisionResult(false, $"The edited script is invalid: {ex.Message}");
        }
        catch (InvalidOperationException ex)
        {
            return new ScriptRevisionResult(false, ex.Message);
        }
        catch (ArgumentException ex)
        {
            return new ScriptRevisionResult(false, $"The edited script is invalid: {ex.Message}");
        }
        catch (ConcurrencyConflictException)
        {
            return new ScriptRevisionResult(
                false, "This production was changed by another request while editing. Refresh and try again.");
        }
    }

    private static ResearchDocumentModel MapResearchDocument(Domain.Productions.ResearchDocument document) => new()
    {
        Id = document.Id,
        VersionNumber = document.VersionNumber,
        Status = document.Status.ToString(),
        Summary = document.Summary,
        CreatedAtUtc = document.CreatedAtUtc.UtcDateTime,
        Sources = document.Sources
            .Select(source => new ResearchSourceModel
            {
                Id = source.Id,
                Url = source.Url,
                Title = source.Title,
                Publisher = source.Publisher,
                PublishedOn = source.PublishedOn,
                Author = source.Author,
                RetrievedAtUtc = source.RetrievedAtUtc.UtcDateTime,
                Facts = source.FactTexts.ToList(),
                Statistics = source.StatisticalClaims.ToList(),
                Quotes = source.QuoteTexts.ToList()
            })
            .ToList(),
        Claims = document.Claims
            .Select(claim => new ResearchClaimModel
            {
                Id = claim.Id,
                Text = claim.Text,
                SourceIds = claim.ReferencedSourceIds.ToList()
            })
            .ToList(),
        Counterarguments = document.CounterargumentTexts.ToList()
    };

    private static ScriptVersionModel MapScriptVersion(Domain.Productions.Script script) => new()
    {
        Id = script.Id,
        VersionNumber = script.VersionNumber,
        Status = script.Status.ToString(),
        Hook = script.Hook,
        Intro = script.Intro,
        Conclusion = script.Conclusion,
        CallToAction = script.CallToAction,
        CreatedAtUtc = script.CreatedAtUtc.UtcDateTime,
        Sections = script.Sections
            .OrderBy(section => section.Order)
            .Select(section => new ScriptSectionSummary
            {
                Id = section.Id,
                Order = section.Order,
                Title = section.Title,
                Narration = section.Narration,
                VisualDirection = section.VisualDirection
            })
            .ToList(),
        Reviews = script.Reviews
            .OrderByDescending(review => review.ReviewNumber)
            .Select(review => new ScriptReviewModel
            {
                ReviewNumber = review.ReviewNumber,
                Disposition = review.Disposition.ToString(),
                Reviewer = review.Reviewer,
                ReviewedAtUtc = review.ReviewedAtUtc.UtcDateTime,
                Findings = review.FindingEntries
                    .Select(finding => new ReviewFindingModel
                    {
                        ScriptSectionId = finding.ScriptSectionId,
                        Severity = finding.Severity.ToString(),
                        Disposition = finding.Disposition.ToString(),
                        Description = finding.Description,
                        RecommendedCorrection = finding.RecommendedCorrection
                    })
                    .ToList()
            })
            .ToList()
    };

    private static WorkflowStepModel MapStepToModel(DomainWorkflowStep step, Guid workflowExecutionId, DomainProduction production)
    {
        var outputAsset = step.OutputAssetId.HasValue
            ? production.Assets.FirstOrDefault(asset => asset.Id == step.OutputAssetId.Value)
            : null;

        return new WorkflowStepModel
        {
            StepId = step.Id,
            WorkflowExecutionId = workflowExecutionId,
            StepName = step.Key,
            Status = step.Status.ToString(),
            AttemptNumber = step.AttemptNumber,
            StartedAtUtc = step.StartedAtUtc?.UtcDateTime,
            CompletedAtUtc = step.CompletedAtUtc?.UtcDateTime,
            ErrorMessage = step.FailureReason,
            Retryable = step.Status == Domain.Enums.WorkflowStepStatus.Failed && step.Retryable,
            OutputAssetReference = outputAsset?.Uri,
        };
    }

    private async Task EnsureOwnerAsync(Guid channelId, string actorUserId, CancellationToken cancellationToken)
    {
        var channel = await _channelRepository.FindAsync(channelId, cancellationToken).ConfigureAwait(false);
        if (channel is null)
        {
            throw new InvalidOperationException("The channel that owns this production was not found.");
        }

        if (!string.Equals(channel.OwnerUserId, actorUserId, StringComparison.Ordinal))
        {
            throw new UnauthorizedAccessException("The actor is not authorized to act on this production.");
        }
    }

    private void InitializeSampleData()
    {
        _channel = new ChannelSummary
        {
            Id = Guid.NewGuid(),
            Name = "TechPulse AI Studio",
            Handle = "@TechPulseAI",
            AvatarUrl = "/images/brand/autocast-mark-1024.png",
            SubscriberCount = 52400,
            PublishingCadence = "3 videos / week (Tue, Thu, Sat)",
            ApprovalMode = ApprovalMode.ReviewMode,
            DefaultPublishTimeUtc = "18:00 UTC",
            TimeZoneId = "UTC",
            TargetAudience = "Senior software engineers, AI architects, backend developers",
            Tone = "Technical, rigorous, high-information-density, direct",
            TargetDurationMinutes = 9,
            IsYouTubeConnected = true,
            Status = "Pipeline Active"
        };

        _providers.AddRange(
        [
            new ProviderHealth
            {
                Name = "Wan 2.2 T2V / I2V",
                Category = "Video Generator",
                Implementation = "RunPod Serverless (RTX 4090 / A100)",
                IsHealthy = true,
                LatencyMs = 120,
                StatusDetails = "Endpoint ready; 2 active worker instances",
                Icon = Icons.Material.Filled.Videocam
            },
            new ProviderHealth
            {
                Name = "Claude 3.7 Sonnet",
                Category = "LLM Engine",
                Implementation = "Anthropic API / Azure Foundry",
                IsHealthy = true,
                LatencyMs = 450,
                StatusDetails = "Structured reasoning prompt active",
                Icon = Icons.Material.Filled.Psychology
            },
            new ProviderHealth
            {
                Name = "ElevenLabs Turbo v2.5",
                Category = "Voice Synthesis",
                Implementation = "ElevenLabs Voice API",
                IsHealthy = true,
                LatencyMs = 280,
                StatusDetails = "Voice profile: 'Adam - Documentary Tech'",
                Icon = Icons.Material.Filled.GraphicEq
            },
            new ProviderHealth
            {
                Name = "Azure Blob Storage",
                Category = "Canonical Storage",
                Implementation = "Azure Storage (Hot tier, ZRS)",
                IsHealthy = true,
                LatencyMs = 25,
                StatusDetails = "Container: /channels/techpulse/productions/",
                Icon = Icons.Material.Filled.CloudUpload
            },
            new ProviderHealth
            {
                Name = "YouTube Data API v3",
                Category = "Publishing & OAuth",
                Implementation = "Google OAuth 2.0 (channel write scope)",
                IsHealthy = true,
                LatencyMs = 180,
                StatusDetails = "OAuth token valid; refresh in 14 days",
                Icon = Icons.Custom.Brands.YouTube
            },
            new ProviderHealth
            {
                Name = "Hangfire Orchestrator",
                Category = "Job Scheduler",
                Implementation = "PostgreSQL Job Storage + Hangfire Server",
                IsHealthy = true,
                LatencyMs = 8,
                StatusDetails = "6 queues running; 0 poison jobs",
                Icon = Icons.Material.Filled.Schedule
            }
        ]);

        var prod1Id = Guid.NewGuid();
        var prod2Id = Guid.NewGuid();
        var prod3Id = Guid.NewGuid();
        var prod4Id = Guid.NewGuid();
        var prod5Id = Guid.NewGuid();

        // 1. Currently rendering on Wan 2.2 via RunPod
        _productions.Add(new ProductionItem
        {
            Id = prod1Id,
            ChannelId = _channel.Id,
            Title = "How Autonomous AI Agents Are Rewriting Production Codebases",
            TopicAngle = "Evaluating multi-agent swarms, self-healing code, and benchmark realities",
            CurrentState = ProductionState.Rendering,
            LastSuccessfulState = ProductionState.ScriptReady,
            TargetPublishDateUtc = DateTime.UtcNow.AddHours(28),
            CreatedAtUtc = DateTime.UtcNow.AddHours(-3),
            UpdatedAtUtc = DateTime.UtcNow.AddMinutes(-5),
            DurationMinutes = 8,
            ProgressPercentage = 65,
            CurrentJobName = "GenerateVideoJob (Scene 5/8 rendering on RunPod Wan 2.2)",
            RunPodJobId = "runpod_job_w22_891bc4a1",
            ThumbnailUrl = "/images/brand/autocast-logo-transparent.png",
            RequiresApproval = false,
            Script = CreateScript1(),
            Steps = CreateStepsForRendering(),
            Assets = CreateAssetsForProd(prod1Id, "ai-agents-code")
        });

        // 2. Awaiting Script Approval in Review Mode
        _productions.Add(new ProductionItem
        {
            Id = prod2Id,
            ChannelId = _channel.Id,
            Title = "The 2026 Microservices Hangover: Why Teams Are Returning to Modular Monoliths",
            TopicAngle = "Network boundary latency, distributed tracing overhead, and pragmatic architecture",
            CurrentState = ProductionState.ScriptReview,
            LastSuccessfulState = ProductionState.ScriptDraft,
            TargetPublishDateUtc = DateTime.UtcNow.AddDays(3),
            CreatedAtUtc = DateTime.UtcNow.AddHours(-6),
            UpdatedAtUtc = DateTime.UtcNow.AddMinutes(-20),
            DurationMinutes = 9,
            ProgressPercentage = 35,
            CurrentJobName = "Paused: Awaiting Operator Script Approval",
            RequiresApproval = true,
            ApprovalType = "Script",
            Script = CreateScript2(),
            Steps = CreateStepsForScriptReview(),
            Assets = CreateAssetsForProd(prod2Id, "microservices-monolith")
        });

        _approvals.Add(new ApprovalRequest
        {
            Id = Guid.NewGuid(),
            ProductionId = prod2Id,
            ProductionTitle = "The 2026 Microservices Hangover: Why Teams Are Returning to Modular Monoliths",
            GateType = "Script",
            CreatedAtUtc = DateTime.UtcNow.AddMinutes(-20),
            Status = "Pending",
            Summary = "Independent AI script review completed with score 94/100. 1 suggestion on pacing.",
            QualityScore = 94,
            FindingsCount = 1
        });

        // 3. Metadata & Thumbnail ready for Upload
        _productions.Add(new ProductionItem
        {
            Id = prod3Id,
            ChannelId = _channel.Id,
            Title = "PostgreSQL 18 Features Every Senior Backend Developer Must Know",
            TopicAngle = "Async I/O query execution, improved logical replication, and JSON query syntax",
            CurrentState = ProductionState.MetadataReady,
            LastSuccessfulState = ProductionState.VideoReady,
            TargetPublishDateUtc = DateTime.UtcNow.AddHours(14),
            CreatedAtUtc = DateTime.UtcNow.AddHours(-18),
            UpdatedAtUtc = DateTime.UtcNow.AddMinutes(-40),
            DurationMinutes = 10,
            ProgressPercentage = 80,
            CurrentJobName = "UploadVideoJob (Preparing YouTube resumable upload)",
            ThumbnailUrl = "/images/brand/autocast-logo-horizontal.png",
            RequiresApproval = false,
            TitleCandidates =
            [
                "PostgreSQL 18 Features Every Senior Backend Developer Must Know",
                "Why PostgreSQL 18 Changes Everything for High-Scale APIs",
                "Stop Doing This in Postgres: 5 Game-Changing Postgres 18 Updates"
            ],
            SelectedTitleCandidate = "PostgreSQL 18 Features Every Senior Backend Developer Must Know",
            Script = CreateScript1(),
            Steps = CreateStepsForMetadataReady(),
            Assets = CreateAssetsForProd(prod3Id, "postgres-18")
        });

        // 4. Scheduled for YouTube publication
        _productions.Add(new ProductionItem
        {
            Id = prod4Id,
            ChannelId = _channel.Id,
            Title = "Building High-Throughput Real-Time Blazor Apps with .NET 10",
            TopicAngle = "Optimizing Blazor Server circuits, static asset bundling, and minimal allocations",
            CurrentState = ProductionState.Scheduled,
            LastSuccessfulState = ProductionState.Uploading,
            TargetPublishDateUtc = DateTime.UtcNow.AddHours(4),
            CreatedAtUtc = DateTime.UtcNow.AddDays(-1),
            UpdatedAtUtc = DateTime.UtcNow.AddHours(-2),
            DurationMinutes = 8,
            ProgressPercentage = 95,
            CurrentJobName = "Scheduled on YouTube for today 18:00 UTC",
            YouTubeVideoId = "dQw4w9WgXcQ",
            ThumbnailUrl = "/images/brand/autocast-logo-horizontal-on-dark.png",
            RequiresApproval = false,
            SelectedTitleCandidate = "Building High-Throughput Real-Time Blazor Apps with .NET 10",
            Script = CreateScript1(),
            Steps = CreateStepsForScheduled(),
            Assets = CreateAssetsForProd(prod4Id, "blazor-net10")
        });

        // 5. Published & Live
        _productions.Add(new ProductionItem
        {
            Id = prod5Id,
            ChannelId = _channel.Id,
            Title = "Wan 2.2 Deep Dive: Running Open-Source Video Models on Serverless GPUs",
            TopicAngle = "Prompt engineering, scene chunking, and FFmpeg assembly pipelines",
            CurrentState = ProductionState.Published,
            LastSuccessfulState = ProductionState.Scheduled,
            TargetPublishDateUtc = DateTime.UtcNow.AddDays(-3),
            CreatedAtUtc = DateTime.UtcNow.AddDays(-4),
            UpdatedAtUtc = DateTime.UtcNow.AddDays(-3),
            DurationMinutes = 7,
            ProgressPercentage = 100,
            CurrentJobName = "Published (Collecting YouTube Analytics)",
            YouTubeVideoId = "v1Oa9U0WpM8",
            ThumbnailUrl = "/images/brand/autocast-logo-transparent.png",
            RequiresApproval = false,
            SelectedTitleCandidate = "Wan 2.2 Deep Dive: Running Open-Source Video Models on Serverless GPUs",
            Script = CreateScript1(),
            Steps = CreateStepsForPublished(),
            Assets = CreateAssetsForProd(prod5Id, "wan-22-deepdive")
        });
    }

    private static ScriptModel CreateScript1()
    {
        return new ScriptModel
        {
            Hook = "Every developer has heard that AI agents will write software by 2027. But what happens when you deploy an autonomous swarm on an active 500,000-line production codebase today?",
            Intro = "In this breakdown, we examine the real-world benchmarks, failure modes, and architectural guardrails required when AI agents transition from code-completion toys to autonomous workflow orchestrators.",
            Conclusion = "Autonomous agents won't replace software engineering—they will elevate engineers into orchestrators who govern constraints, validation suites, and state machines.",
            Cta = "If you're building autonomous pipelines in .NET or Python, subscribe and grab our open architecture blueprint in the description below.",
            QualityScore = 96,
            OriginalityScore = 98,
            Sections =
            [
                new ScriptSectionModel
                {
                    Index = 1,
                    Title = "The Illusion of Infinite Context",
                    Narration = "Context windows have exploded to millions of tokens, but retrieval degradation remains a silent killer for complex refactors.",
                    VisualDirection = "Cinematic 3D graph visualization showing a massive codebase tree collapsing under attention saturation. Tech cyber aesthetic, dark background.",
                    DurationSeconds = 12,
                    ClipStatus = "Ready",
                    ClipJobId = "rp_clip_01"
                },
                new ScriptSectionModel
                {
                    Index = 2,
                    Title = "State Machines Over Mega-Prompts",
                    Narration = "The key breakthrough is treating the agent as a finite state machine: every action is atomic, observable, and retryable.",
                    VisualDirection = "Clean motion graphic of state nodes transitioning: Idea -> Research -> Code -> Test -> Verify. Glowing neon cyan lines connecting nodes.",
                    DurationSeconds = 14,
                    ClipStatus = "Ready",
                    ClipJobId = "rp_clip_02"
                },
                new ScriptSectionModel
                {
                    Index = 3,
                    Title = "The Wan 2.2 Visual Pipeline",
                    Narration = "By pairing structured visual direction cues with open-source video models like Wan 2.2 on serverless GPUs, entire scene cuts generate in parallel.",
                    VisualDirection = "High-tech server rack illuminated by cyan and amber LED strips with pulse telemetry displaying GPU utilization gauges.",
                    DurationSeconds = 11,
                    ClipStatus = "Rendering",
                    ClipJobId = "rp_clip_03"
                }
            ],
            ReviewFindings =
            [
                new ReviewFinding
                {
                    Category = "Originality",
                    Severity = "Pass",
                    Description = "Originality score 98%. No duplicated paragraphs from prior channel scripts.",
                    Recommendation = "None needed.",
                    Passed = true
                },
                new ReviewFinding
                {
                    Category = "Factual Support",
                    Severity = "Pass",
                    Description = "All claims regarding Wan 2.2 and context window benchmarks backed by verified sources.",
                    Recommendation = "Ensure citation links appear in video description.",
                    Passed = true
                }
            ]
        };
    }

    private static ScriptModel CreateScript2()
    {
        return new ScriptModel
        {
            Hook = "Between 2018 and 2023, every engineering team broke their monolith into fifty microservices. In 2026, those same teams are quietly merging them back together. Here is why.",
            Intro = "Microservices solved an organizational problem for Netflix and Amazon, but created an operational nightmare for medium-sized teams who didn't have 200 platform engineers.",
            Conclusion = "The lesson of the microservices era isn't that distributed systems are bad—it's that boundaries belong around domain boundaries, not network protocols.",
            Cta = "Drop a comment with your architecture: are you team modular monolith or team microservices? Hit subscribe for weekly deep dives.",
            QualityScore = 94,
            OriginalityScore = 96,
            Sections =
            [
                new ScriptSectionModel
                {
                    Index = 1,
                    Title = "The Distributed Latency Tax",
                    Narration = "A single user click shouldn't trigger twelve inter-service HTTP calls over Kubernetes ingress, yet that became standard practice.",
                    VisualDirection = "Isometric architectural flow diagram showing packet hops cascading through microservices with glowing red latency bars.",
                    DurationSeconds = 14,
                    ClipStatus = "Queued"
                },
                new ScriptSectionModel
                {
                    Index = 2,
                    Title = "Enter the Modular Monolith",
                    Narration = "With strict compiler-enforced package boundaries and in-process messaging, teams achieve 10x the throughput with zero network hops.",
                    VisualDirection = "A sleek obsidian container housing neatly interlocking glowing circuit modules, illuminating with blue light.",
                    DurationSeconds = 15,
                    ClipStatus = "Queued"
                }
            ],
            ReviewFindings =
            [
                new ReviewFinding
                {
                    Category = "Duration",
                    Severity = "Suggestion",
                    Description = "Section 2 pacing is slightly brisk at 145 words per minute.",
                    Recommendation = "Slightly expand the real-world migration example by 30 seconds for optimal audience retention.",
                    Passed = true
                }
            ]
        };
    }

    private static List<WorkflowStepModel> CreateStepsForRendering()
    {
        return
        [
            new() { StepOrder = 1, StepName = "GenerateTopicJob", Status = "Completed", StartedAtUtc = DateTime.UtcNow.AddHours(-3), CompletedAtUtc = DateTime.UtcNow.AddHours(-2).AddMinutes(-50), ProviderName = "Claude 3.7", JobId = "job_101" },
            new() { StepOrder = 2, StepName = "ResearchTopicJob", Status = "Completed", StartedAtUtc = DateTime.UtcNow.AddHours(-2).AddMinutes(-48), CompletedAtUtc = DateTime.UtcNow.AddHours(-2).AddMinutes(-20), ProviderName = "Perplexity / Tavily", JobId = "job_102" },
            new() { StepOrder = 3, StepName = "GenerateScriptJob", Status = "Completed", StartedAtUtc = DateTime.UtcNow.AddHours(-2).AddMinutes(-18), CompletedAtUtc = DateTime.UtcNow.AddHours(-2), ProviderName = "Claude 3.7", JobId = "job_103" },
            new() { StepOrder = 4, StepName = "ReviewScriptJob", Status = "Completed", StartedAtUtc = DateTime.UtcNow.AddHours(-1).AddMinutes(-58), CompletedAtUtc = DateTime.UtcNow.AddHours(-1).AddMinutes(-45), ProviderName = "Claude 3.7 (Review Pass)", JobId = "job_104" },
            new() { StepOrder = 5, StepName = "GenerateAudioJob", Status = "Completed", StartedAtUtc = DateTime.UtcNow.AddHours(-1).AddMinutes(-40), CompletedAtUtc = DateTime.UtcNow.AddHours(-1).AddMinutes(-20), ProviderName = "ElevenLabs Turbo v2.5", JobId = "job_105" },
            new() { StepOrder = 6, StepName = "GenerateVideoJob", Status = "InProgress", StartedAtUtc = DateTime.UtcNow.AddHours(-1).AddMinutes(-10), ProviderName = "Wan 2.2 on RunPod Serverless", JobId = "job_106" },
            new() { StepOrder = 7, StepName = "AssembleVideoJob", Status = "Pending", ProviderName = "FFmpeg Worker" },
            new() { StepOrder = 8, StepName = "ValidateVideoJob", Status = "Pending", ProviderName = "Video Inspector" },
            new() { StepOrder = 9, StepName = "GenerateMetadataJob", Status = "Pending", ProviderName = "Claude 3.7" },
            new() { StepOrder = 10, StepName = "UploadVideoJob", Status = "Pending", ProviderName = "YouTube API v3" }
        ];
    }

    private static List<WorkflowStepModel> CreateStepsForScriptReview()
    {
        return
        [
            new() { StepOrder = 1, StepName = "GenerateTopicJob", Status = "Completed", StartedAtUtc = DateTime.UtcNow.AddHours(-6), CompletedAtUtc = DateTime.UtcNow.AddHours(-5).AddMinutes(-50), ProviderName = "Claude 3.7", JobId = "job_201" },
            new() { StepOrder = 2, StepName = "ResearchTopicJob", Status = "Completed", StartedAtUtc = DateTime.UtcNow.AddHours(-5).AddMinutes(-48), CompletedAtUtc = DateTime.UtcNow.AddHours(-5).AddMinutes(-10), ProviderName = "Perplexity / Tavily", JobId = "job_202" },
            new() { StepOrder = 3, StepName = "GenerateScriptJob", Status = "Completed", StartedAtUtc = DateTime.UtcNow.AddHours(-5), CompletedAtUtc = DateTime.UtcNow.AddHours(-4).AddMinutes(-30), ProviderName = "Claude 3.7", JobId = "job_203" },
            new() { StepOrder = 4, StepName = "ReviewScriptJob", Status = "Completed", StartedAtUtc = DateTime.UtcNow.AddHours(-4).AddMinutes(-25), CompletedAtUtc = DateTime.UtcNow.AddHours(-4).AddMinutes(-10), ProviderName = "Claude 3.7 (Review Pass)", JobId = "job_204" },
            new() { StepOrder = 5, StepName = "OperatorApproval", Status = "InProgress", StartedAtUtc = DateTime.UtcNow.AddMinutes(-20), ProviderName = "Human Reviewer Gate", JobId = "gate_script_205" }
        ];
    }

    private static List<WorkflowStepModel> CreateStepsForMetadataReady()
    {
        return
        [
            new() { StepOrder = 1, StepName = "GenerateTopicJob", Status = "Completed", StartedAtUtc = DateTime.UtcNow.AddHours(-18), CompletedAtUtc = DateTime.UtcNow.AddHours(-17).AddMinutes(-50), ProviderName = "Claude 3.7", JobId = "job_301" },
            new() { StepOrder = 2, StepName = "ResearchTopicJob", Status = "Completed", StartedAtUtc = DateTime.UtcNow.AddHours(-17).AddMinutes(-48), CompletedAtUtc = DateTime.UtcNow.AddHours(-17), ProviderName = "Perplexity / Tavily", JobId = "job_302" },
            new() { StepOrder = 3, StepName = "GenerateScriptJob", Status = "Completed", StartedAtUtc = DateTime.UtcNow.AddHours(-16).AddMinutes(-50), CompletedAtUtc = DateTime.UtcNow.AddHours(-16), ProviderName = "Claude 3.7", JobId = "job_303" },
            new() { StepOrder = 4, StepName = "ReviewScriptJob", Status = "Completed", StartedAtUtc = DateTime.UtcNow.AddHours(-15).AddMinutes(-55), CompletedAtUtc = DateTime.UtcNow.AddHours(-15).AddMinutes(-40), ProviderName = "Claude 3.7 (Review Pass)", JobId = "job_304" },
            new() { StepOrder = 5, StepName = "GenerateAudioJob", Status = "Completed", StartedAtUtc = DateTime.UtcNow.AddHours(-15).AddMinutes(-30), CompletedAtUtc = DateTime.UtcNow.AddHours(-15), ProviderName = "ElevenLabs", JobId = "job_305" },
            new() { StepOrder = 6, StepName = "GenerateVideoJob", Status = "Completed", StartedAtUtc = DateTime.UtcNow.AddHours(-14).AddMinutes(-50), CompletedAtUtc = DateTime.UtcNow.AddHours(-12), ProviderName = "Wan 2.2 on RunPod", JobId = "job_306" },
            new() { StepOrder = 7, StepName = "AssembleVideoJob", Status = "Completed", StartedAtUtc = DateTime.UtcNow.AddHours(-11).AddMinutes(-50), CompletedAtUtc = DateTime.UtcNow.AddHours(-11), ProviderName = "FFmpeg Assembly", JobId = "job_307" },
            new() { StepOrder = 8, StepName = "ValidateVideoJob", Status = "Completed", StartedAtUtc = DateTime.UtcNow.AddHours(-10).AddMinutes(-55), CompletedAtUtc = DateTime.UtcNow.AddHours(-10).AddMinutes(-45), ProviderName = "Video Inspector", JobId = "job_308" },
            new() { StepOrder = 9, StepName = "GenerateMetadataJob", Status = "Completed", StartedAtUtc = DateTime.UtcNow.AddHours(-10).AddMinutes(-40), CompletedAtUtc = DateTime.UtcNow.AddHours(-10), ProviderName = "Claude 3.7", JobId = "job_309" },
            new() { StepOrder = 10, StepName = "UploadVideoJob", Status = "InProgress", StartedAtUtc = DateTime.UtcNow.AddMinutes(-40), ProviderName = "YouTube API v3", JobId = "job_310" }
        ];
    }

    private static List<WorkflowStepModel> CreateStepsForScheduled()
    {
        return
        [
            new() { StepOrder = 1, StepName = "Full Pipeline (1-9)", Status = "Completed", StartedAtUtc = DateTime.UtcNow.AddDays(-1), CompletedAtUtc = DateTime.UtcNow.AddHours(-4), ProviderName = "Orchestrator", JobId = "batch_400" },
            new() { StepOrder = 10, StepName = "UploadVideoJob", Status = "Completed", StartedAtUtc = DateTime.UtcNow.AddHours(-4), CompletedAtUtc = DateTime.UtcNow.AddHours(-3), ProviderName = "YouTube API v3", JobId = "job_410" },
            new() { StepOrder = 11, StepName = "ScheduleVideoJob", Status = "Completed", StartedAtUtc = DateTime.UtcNow.AddHours(-3), CompletedAtUtc = DateTime.UtcNow.AddHours(-2).AddMinutes(-50), ProviderName = "YouTube Scheduler", JobId = "job_411" }
        ];
    }

    private static List<WorkflowStepModel> CreateStepsForPublished()
    {
        return
        [
            new() { StepOrder = 1, StepName = "Full Pipeline Execution", Status = "Completed", StartedAtUtc = DateTime.UtcNow.AddDays(-4), CompletedAtUtc = DateTime.UtcNow.AddDays(-3).AddHours(-6), ProviderName = "Orchestrator", JobId = "batch_500" },
            new() { StepOrder = 11, StepName = "ScheduleVideoJob", Status = "Completed", StartedAtUtc = DateTime.UtcNow.AddDays(-3).AddHours(-5), CompletedAtUtc = DateTime.UtcNow.AddDays(-3).AddHours(-4), ProviderName = "YouTube Scheduler", JobId = "job_511" },
            new() { StepOrder = 12, StepName = "CollectAnalyticsJob", Status = "InProgress", StartedAtUtc = DateTime.UtcNow.AddHours(-1), ProviderName = "YouTube Analytics API", JobId = "job_512" }
        ];
    }

    private static List<ProductionAssetModel> CreateAssetsForProd(Guid prodId, string slug)
    {
        var basePath = $"/channels/techpulse/productions/{prodId}";
        return
        [
            new() { FileName = "topic.json", BlobPath = $"{basePath}/topic.json", ContentType = "application/json", FileSizeBytes = 1840, Checksum = "e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855", AssetType = "Topic" },
            new() { FileName = "research.json", BlobPath = $"{basePath}/research.json", ContentType = "application/json", FileSizeBytes = 48520, Checksum = "ca978112ca1bbdcafac231b39a23dc4da786eff8147c4e72b9807785afee48bb", AssetType = "Research" },
            new() { FileName = "script.json", BlobPath = $"{basePath}/script.json", ContentType = "application/json", FileSizeBytes = 24100, Checksum = "3e23e8160039594a33894f6564e1b1348bbd7a0088d42c4acb73eeaed59c009d", AssetType = "Script" },
            new() { FileName = "narration.mp3", BlobPath = $"{basePath}/narration.mp3", ContentType = "audio/mpeg", FileSizeBytes = 12582912, Checksum = "2e7d2c03a9507ae265ecf5b5356885a53393a2029d241394997265a1a25aefc6", AssetType = "Audio" },
            new() { FileName = "video.mp4", BlobPath = $"{basePath}/video.mp4", ContentType = "video/mp4", FileSizeBytes = 348127232, Checksum = "185f8db32271fe25f561a6fc938b2e264306ec304eda518007d1764826381969", AssetType = "Video" },
            new() { FileName = "thumbnail.png", BlobPath = $"{basePath}/thumbnail.png", ContentType = "image/png", FileSizeBytes = 1420500, Checksum = "3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855a", AssetType = "Thumbnail" },
            new() { FileName = "captions.srt", BlobPath = $"{basePath}/captions.srt", ContentType = "text/plain", FileSizeBytes = 18450, Checksum = "4e07408562bedb8b60ce05c1decfe3ad16b72230967de01f640b7e4729b49fce", AssetType = "Captions" },
            new() { FileName = "metadata.json", BlobPath = $"{basePath}/metadata.json", ContentType = "application/json", FileSizeBytes = 4120, Checksum = "4b227777d4dd1fc61c6f884f48641d02b4d121d3fd328cb08b5531fcacdabf8a", AssetType = "Metadata" }
        ];
    }
}
