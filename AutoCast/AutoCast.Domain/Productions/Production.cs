using AutoCast.Domain.Common;
using AutoCast.Domain.Enums;
using AutoCast.Domain.Channels;

namespace AutoCast.Domain.Productions;

public sealed class Production
{
    private Production()
    {
        ContentIdea = null!;
    }

    private Production(Guid channelId, ContentIdea contentIdea, DateTimeOffset createdAtUtc)
    {
        Id = Guid.NewGuid();
        ChannelId = channelId;
        ContentIdea = contentIdea;
        ContentIdeaId = contentIdea.Id;
        CreatedAtUtc = DomainGuard.Utc(createdAtUtc, nameof(createdAtUtc));
        UpdatedAtUtc = CreatedAtUtc;
        Version = 1;
        State = ProductionState.Idea;
        LastSuccessfulState = ProductionState.Idea;
        AiDisclosure = AiDisclosureLevel.None;
    }

    public Guid Id { get; private set; }
    public Guid ChannelId { get; private set; }
    public Guid ContentIdeaId { get; private set; }
    public ContentIdea ContentIdea { get; private set; }
    public ProductionState State { get; private set; }
    public ProductionState LastSuccessfulState { get; private set; }
    public AiDisclosureLevel AiDisclosure { get; private set; }
    public DateTimeOffset CreatedAtUtc { get; private set; }
    public DateTimeOffset UpdatedAtUtc { get; private set; }
    public long Version { get; private set; }
    public ProductionState? ApprovalWaitResumeState { get; private set; }
    public Guid? PendingApprovalId { get; private set; }
    public Guid? PendingApprovalWorkflowStepId { get; private set; }
    public ProductionState? FailedStage { get; private set; }
    public Guid? FailedWorkflowStepId { get; private set; }
    public string? FailureReason { get; private set; }
    public DateTimeOffset? FailedAtUtc { get; private set; }
    public bool Retryable { get; private set; }
    public ProductionState? CancelledFromState { get; private set; }
    public DateTimeOffset? CancelledAtUtc { get; private set; }
    public string? CancellationReason { get; private set; }
    public Publication? Publication { get; private set; }

    private List<ResearchDocument> ResearchEntries { get; set; } = [];
    private List<Script> ScriptEntries { get; set; } = [];
    private List<ProductionAsset> AssetEntries { get; set; } = [];
    private List<VideoRender> VideoRenderEntries { get; set; } = [];
    private List<Thumbnail> ThumbnailEntries { get; set; } = [];
    private List<PublicationMetadata> MetadataEntries { get; set; } = [];
    private List<Approval> ApprovalEntries { get; set; } = [];
    private List<ProductionStateTransition> StateTransitionEntries { get; set; } = [];
    private List<WorkflowExecution> WorkflowEntries { get; set; } = [];

    public IReadOnlyCollection<ResearchDocument> ResearchDocuments => ResearchEntries.AsReadOnly();
    public IReadOnlyCollection<Script> Scripts => ScriptEntries.AsReadOnly();
    public IReadOnlyCollection<ProductionAsset> Assets => AssetEntries.AsReadOnly();
    public IReadOnlyCollection<VideoRender> VideoRenders => VideoRenderEntries.AsReadOnly();
    public IReadOnlyCollection<Thumbnail> Thumbnails => ThumbnailEntries.AsReadOnly();
    public IReadOnlyCollection<PublicationMetadata> PublicationMetadataVersions => MetadataEntries.AsReadOnly();
    public IReadOnlyCollection<Approval> Approvals => ApprovalEntries.AsReadOnly();
    public IReadOnlyCollection<ProductionStateTransition> StateTransitions => StateTransitionEntries.AsReadOnly();
    public IReadOnlyCollection<WorkflowExecution> WorkflowExecutions => WorkflowEntries.AsReadOnly();

    internal static Production Create(Guid channelId, ContentIdea contentIdea, DateTimeOffset createdAtUtc)
    {
        ArgumentNullException.ThrowIfNull(contentIdea);
        if (channelId == Guid.Empty || contentIdea.ChannelId != channelId)
        {
            throw new DomainRuleViolationException("A production and its idea must belong to the same channel.");
        }

        if (contentIdea.Status is not (ContentIdeaStatus.Accepted or ContentIdeaStatus.Scheduled))
        {
            throw new DomainRuleViolationException("Only accepted or scheduled ideas can become productions.");
        }

        return new Production(channelId, contentIdea, createdAtUtc);
    }

    public void SetAiDisclosure(AiDisclosureLevel disclosure, DateTimeOffset changedAtUtc)
    {
        EnsureValidDisclosure(disclosure);
        var timestamp = EnsureTouchable(changedAtUtc);
        AiDisclosure = disclosure;
        Touch(timestamp);
    }

    public ResearchDocument AddResearchDocument(string summary, DateTimeOffset createdAtUtc)
    {
        var timestamp = EnsureTouchable(createdAtUtc);
        var version = ResearchEntries.Count == 0 ? 1 : ResearchEntries.Max(document => document.VersionNumber) + 1;
        var document = new ResearchDocument(Id, version, summary, timestamp);
        ResearchEntries.Add(document);
        Touch(timestamp);
        return document;
    }

    public ResearchSource AddResearchSource(
        Guid documentId,
        string url,
        string title,
        string publisher,
        DateOnly? publishedOn,
        string? author,
        IEnumerable<string> facts,
        IEnumerable<string> statistics,
        IEnumerable<string> quotes,
        DateTimeOffset retrievedAtUtc)
    {
        var timestamp = EnsureTouchable(retrievedAtUtc);
        var document = GetResearchDocument(documentId);
        var source = new ResearchSource(
            document.Id,
            url,
            title,
            publisher,
            publishedOn,
            author,
            facts,
            statistics,
            quotes,
            timestamp);
        document.AddSource(source);
        Touch(timestamp);
        return source;
    }

    public ResearchClaim AddResearchClaim(Guid documentId, string text, IEnumerable<Guid> sourceIds, DateTimeOffset changedAtUtc)
    {
        var timestamp = EnsureTouchable(changedAtUtc);
        var document = GetResearchDocument(documentId);
        var claim = new ResearchClaim(document.Id, text, sourceIds);
        document.AddClaim(claim);
        Touch(timestamp);
        return claim;
    }

    public void AddResearchCounterargument(Guid documentId, string counterargument, DateTimeOffset changedAtUtc)
    {
        var timestamp = EnsureTouchable(changedAtUtc);
        GetResearchDocument(documentId).AddCounterargument(counterargument);
        Touch(timestamp);
    }

    public void MarkResearchReady(Guid documentId, DateTimeOffset changedAtUtc)
    {
        var timestamp = EnsureTouchable(changedAtUtc);
        GetResearchDocument(documentId).MarkReady();
        Touch(timestamp);
    }

    public Script AddScript(
        string hook,
        string intro,
        IEnumerable<ScriptSectionDraft> sections,
        string conclusion,
        string callToAction,
        DateTimeOffset createdAtUtc)
    {
        var timestamp = EnsureTouchable(createdAtUtc);
        var version = ScriptEntries.Count == 0 ? 1 : ScriptEntries.Max(script => script.VersionNumber) + 1;
        var script = new Script(Id, version, hook, intro, sections, conclusion, callToAction, timestamp);
        ScriptEntries.Add(script);
        Touch(timestamp);
        return script;
    }

    public ScriptReview RecordScriptReview(
        Guid scriptId,
        ReviewDisposition disposition,
        string reviewer,
        IEnumerable<ReviewFindingDraft> findings,
        DateTimeOffset reviewedAtUtc)
    {
        var timestamp = EnsureTouchable(reviewedAtUtc);
        var script = GetScript(scriptId);
        script.AddReview(disposition, reviewer, findings, timestamp);
        var review = script.Reviews.OrderByDescending(candidate => candidate.ReviewNumber).First();
        Touch(timestamp);
        return review;
    }

    public void MarkScriptReady(Guid scriptId, DateTimeOffset changedAtUtc)
    {
        var timestamp = EnsureTouchable(changedAtUtc);
        GetScript(scriptId).MarkReady();
        Touch(timestamp);
    }

    public ProductionAsset AddAsset(
        ProductionAssetKind kind,
        string uri,
        string mediaType,
        long sizeBytes,
        string sha256Checksum,
        Guid? producingWorkflowStepId,
        int versionNumber,
        Guid? replacesAssetId,
        Guid? sceneId,
        DateTimeOffset createdAtUtc,
        int? durationSeconds = null)
    {
        var timestamp = EnsureTouchable(createdAtUtc);
        if (replacesAssetId is { } replacesId && AssetEntries.All(asset => asset.Id != replacesId))
        {
            throw new DomainRuleViolationException("A replacement asset must reference an asset owned by this production.");
        }

        if (sceneId is { } targetSceneId &&
            VideoRenderEntries.SelectMany(render => render.Scenes).All(scene => scene.Id != targetSceneId))
        {
            throw new DomainRuleViolationException("A scene asset must reference a scene owned by this production.");
        }

        if ((kind == ProductionAssetKind.SceneClip) != sceneId.HasValue)
        {
            throw new DomainRuleViolationException("Scene-clip assets require a scene link and other asset kinds cannot have one.");
        }

        if (producingWorkflowStepId is { } stepId &&
            WorkflowEntries.SelectMany(execution => execution.Steps).All(step => step.Id != stepId))
        {
            throw new DomainRuleViolationException("A produced asset must reference a workflow step owned by this production.");
        }

        var asset = new ProductionAsset(
            Id,
            kind,
            uri,
            mediaType,
            sizeBytes,
            sha256Checksum,
            producingWorkflowStepId,
            versionNumber,
            replacesAssetId,
            sceneId,
            timestamp,
            durationSeconds);
        if (AssetEntries.Any(existing =>
                existing.Kind == kind &&
                existing.VersionNumber == versionNumber &&
                existing.SceneId == sceneId))
        {
            throw new DomainRuleViolationException("An asset version must be unique within its production and type.");
        }

        AssetEntries.Add(asset);
        Touch(timestamp);
        return asset;
    }

    public VideoRender AddVideoRender(string providerName, DateTimeOffset createdAtUtc)
    {
        var timestamp = EnsureTouchable(createdAtUtc);
        var version = VideoRenderEntries.Count == 0 ? 1 : VideoRenderEntries.Max(render => render.VersionNumber) + 1;
        var render = new VideoRender(Id, version, providerName, timestamp);
        VideoRenderEntries.Add(render);
        Touch(timestamp);
        return render;
    }

    public SceneBrief AddSceneBrief(
        Guid videoRenderId,
        Guid scriptId,
        Guid scriptSectionId,
        int order,
        int durationSeconds,
        string prompt,
        DateTimeOffset changedAtUtc)
    {
        var timestamp = EnsureTouchable(changedAtUtc);
        var scene = GetVideoRender(videoRenderId).AddScene(
            GetScript(scriptId),
            scriptSectionId,
            order,
            durationSeconds,
            prompt);
        Touch(timestamp);
        return scene;
    }

    public void AttachSceneClip(Guid videoRenderId, Guid sceneId, Guid assetId, DateTimeOffset changedAtUtc)
    {
        var timestamp = EnsureTouchable(changedAtUtc);
        var asset = GetAsset(assetId);
        GetVideoRender(videoRenderId).AttachClip(sceneId, asset);
        Touch(timestamp);
    }

    /// <summary>Submits (or idempotently re-acknowledges) a remote render job for one scene (TASK-MEDIA-04).</summary>
    public void SubmitSceneRender(Guid videoRenderId, Guid sceneId, string remoteJobId, DateTimeOffset submittedAtUtc)
    {
        var timestamp = EnsureTouchable(submittedAtUtc);
        GetVideoRender(videoRenderId).SubmitScene(sceneId, remoteJobId, timestamp);
        Touch(timestamp);
    }

    /// <summary>Records that one scene's remote render job has started running (TASK-MEDIA-05).</summary>
    public void MarkSceneRenderRunning(Guid videoRenderId, Guid sceneId, DateTimeOffset changedAtUtc)
    {
        var timestamp = EnsureTouchable(changedAtUtc);
        GetVideoRender(videoRenderId).MarkSceneRunning(sceneId, timestamp);
        Touch(timestamp);
    }

    /// <summary>Records that one scene's render completed; its clip must already be attached via <see cref="AttachSceneClip"/> (TASK-MEDIA-06).</summary>
    public void MarkSceneRenderCompleted(Guid videoRenderId, Guid sceneId, DateTimeOffset completedAtUtc)
    {
        var timestamp = EnsureTouchable(completedAtUtc);
        GetVideoRender(videoRenderId).MarkSceneCompleted(sceneId, timestamp);
        Touch(timestamp);
    }

    /// <summary>Records that one scene's render failed - reported by the provider, timed out, or exhausted its attempt cap (TASK-MEDIA-05/06).</summary>
    public void MarkSceneRenderFailed(Guid videoRenderId, Guid sceneId, string reason, DateTimeOffset failedAtUtc)
    {
        var timestamp = EnsureTouchable(failedAtUtc);
        GetVideoRender(videoRenderId).MarkSceneFailed(sceneId, reason, timestamp);
        Touch(timestamp);
    }

    public void SubmitVideoRender(Guid videoRenderId, string remoteJobId, DateTimeOffset submittedAtUtc)
    {
        var timestamp = EnsureTouchable(submittedAtUtc);
        GetVideoRender(videoRenderId).Submit(remoteJobId, timestamp);
        Touch(timestamp);
    }

    public void MarkVideoRenderRunning(Guid videoRenderId, DateTimeOffset changedAtUtc)
    {
        var timestamp = EnsureTouchable(changedAtUtc);
        GetVideoRender(videoRenderId).MarkRunning(timestamp);
        Touch(timestamp);
    }

    public void CompleteVideoRender(
        Guid videoRenderId,
        Guid outputAssetId,
        DateTimeOffset completedAtUtc)
    {
        var timestamp = EnsureTouchable(completedAtUtc);
        var output = GetAsset(outputAssetId);
        if (output.Kind != ProductionAssetKind.FinalVideo)
        {
            throw new DomainRuleViolationException("A completed render must reference a final-video asset.");
        }

        GetVideoRender(videoRenderId).MarkCompleted(outputAssetId, timestamp);
        Touch(timestamp);
    }

    public void FailVideoRender(Guid videoRenderId, string reason, DateTimeOffset failedAtUtc)
    {
        var timestamp = EnsureTouchable(failedAtUtc);
        var render = GetVideoRender(videoRenderId);
        render.MarkFailed(reason, timestamp);
        Touch(timestamp);
    }

    /// <summary>
    /// Records a final-video validation outcome and its typed findings on the render (TASK-MEDIA-09,
    /// DISC-02). <paramref name="actualDurationSeconds"/> is the authoritative measured duration used
    /// later to derive chapter timing (TASK-META-05); omit it when the validating provider could not
    /// determine one.
    /// </summary>
    public void RecordVideoValidation(
        Guid videoRenderId,
        bool isValid,
        IEnumerable<VideoValidationFindingDraft> findings,
        DateTimeOffset validatedAtUtc,
        int? actualDurationSeconds = null)
    {
        var timestamp = EnsureTouchable(validatedAtUtc);
        GetVideoRender(videoRenderId).RecordValidation(isValid, findings, timestamp, actualDurationSeconds);
        Touch(timestamp);
    }

    public void CancelVideoRender(Guid videoRenderId, DateTimeOffset cancelledAtUtc)
    {
        var timestamp = EnsureTouchable(cancelledAtUtc);
        GetVideoRender(videoRenderId).Cancel(timestamp);
        Touch(timestamp);
    }

    public Thumbnail AddThumbnail(string prompt, DateTimeOffset createdAtUtc)
    {
        var timestamp = EnsureTouchable(createdAtUtc);
        var version = ThumbnailEntries.Count == 0 ? 1 : ThumbnailEntries.Max(thumbnail => thumbnail.VersionNumber) + 1;
        var thumbnail = new Thumbnail(Id, version, prompt, timestamp);
        ThumbnailEntries.Add(thumbnail);
        Touch(timestamp);
        return thumbnail;
    }

    public ThumbnailCandidate AddThumbnailCandidate(Guid thumbnailId, string prompt, DateTimeOffset createdAtUtc)
    {
        var timestamp = EnsureTouchable(createdAtUtc);
        var candidate = GetThumbnail(thumbnailId).AddCandidate(prompt, timestamp);
        Touch(timestamp);
        return candidate;
    }

    public void MarkThumbnailCandidateReady(Guid thumbnailId, Guid candidateId, Guid assetId, DateTimeOffset changedAtUtc)
    {
        var timestamp = EnsureTouchable(changedAtUtc);
        var asset = GetAsset(assetId);
        GetThumbnail(thumbnailId).GetCandidate(candidateId).MarkReady(asset);
        Touch(timestamp);
    }

    public void FailThumbnailCandidate(Guid thumbnailId, Guid candidateId, DateTimeOffset changedAtUtc)
    {
        var timestamp = EnsureTouchable(changedAtUtc);
        GetThumbnail(thumbnailId).GetCandidate(candidateId).MarkFailed();
        Touch(timestamp);
    }

    public void SelectThumbnailCandidate(Guid thumbnailId, Guid candidateId, DateTimeOffset changedAtUtc)
    {
        var timestamp = EnsureTouchable(changedAtUtc);
        GetThumbnail(thumbnailId).SelectCandidate(candidateId);
        Touch(timestamp);
    }

    public PublicationMetadata AddPublicationMetadata(
        string description,
        IEnumerable<string> tags,
        IEnumerable<string> hashtags,
        string thumbnailPrompt,
        string? playlistRecommendation,
        string? pinnedCommentDraft,
        string? shortDescription,
        string? socialPromotionText,
        DateTimeOffset createdAtUtc)
    {
        var timestamp = EnsureTouchable(createdAtUtc);
        var version = MetadataEntries.Count == 0 ? 1 : MetadataEntries.Max(metadata => metadata.VersionNumber) + 1;
        var metadata = new PublicationMetadata(
            Id,
            version,
            description,
            tags,
            hashtags,
            thumbnailPrompt,
            playlistRecommendation,
            pinnedCommentDraft,
            shortDescription,
            socialPromotionText,
            timestamp);
        MetadataEntries.Add(metadata);
        Touch(timestamp);
        return metadata;
    }

    public TitleCandidate AddTitleCandidate(
        Guid metadataId,
        string title,
        string style,
        DateTimeOffset createdAtUtc)
    {
        var timestamp = EnsureTouchable(createdAtUtc);
        var candidate = GetMetadata(metadataId).AddTitleCandidate(title, style, timestamp);
        Touch(timestamp);
        return candidate;
    }

    public void SelectTitleCandidate(Guid metadataId, Guid titleCandidateId, DateTimeOffset changedAtUtc)
    {
        var timestamp = EnsureTouchable(changedAtUtc);
        GetMetadata(metadataId).SelectTitleCandidate(titleCandidateId);
        Touch(timestamp);
    }

    public MetadataChapter AddMetadataChapter(
        Guid metadataId,
        int order,
        int startSeconds,
        string title,
        DateTimeOffset changedAtUtc)
    {
        var timestamp = EnsureTouchable(changedAtUtc);
        var chapter = GetMetadata(metadataId).AddChapter(order, startSeconds, title);
        Touch(timestamp);
        return chapter;
    }

    public void MarkMetadataReady(Guid metadataId, DateTimeOffset changedAtUtc)
    {
        var timestamp = EnsureTouchable(changedAtUtc);
        GetMetadata(metadataId).ValidateReady();
        Touch(timestamp);
    }

    public Publication CreatePublication(PublicationPrivacy privacy, DateTimeOffset createdAtUtc)
    {
        var timestamp = EnsureTouchable(createdAtUtc);
        if (Publication is not null)
        {
            if (Publication.Privacy != privacy)
            {
                Publication.ChangePrivacy(privacy, timestamp);
                Touch(timestamp);
            }

            return Publication;
        }

        Publication = new Publication(Id, privacy, timestamp);
        Touch(timestamp);
        return Publication;
    }

    public void RecordPublicationUploadIdentifiers(
        string? youTubeVideoId,
        string? uploadSessionId,
        DateTimeOffset changedAtUtc)
    {
        var timestamp = EnsureTouchable(changedAtUtc);
        GetPublication().RecordUploadIdentifiers(youTubeVideoId, uploadSessionId, timestamp);
        Touch(timestamp);
    }

    public void MarkPublicationPartialFailure(string reason, DateTimeOffset changedAtUtc)
    {
        var timestamp = EnsureTouchable(changedAtUtc);
        GetPublication().MarkPartialFailure(reason, timestamp);
        Touch(timestamp);
    }

    public void MarkPublicationFailed(string reason, DateTimeOffset changedAtUtc)
    {
        var timestamp = EnsureTouchable(changedAtUtc);
        GetPublication().MarkFailed(reason, timestamp);
        Touch(timestamp);
    }

    public void SchedulePublication(
        Guid workflowStepId,
        DateTimeOffset scheduledAtUtc,
        DateTimeOffset changedAtUtc)
    {
        var timestamp = EnsureTouchable(changedAtUtc);
        var transition = ValidateStateAdvance(workflowStepId, timestamp);
        if (transition.NextState != ProductionState.Scheduled)
        {
            throw new DomainRuleViolationException("Publication can only be scheduled while uploading.");
        }

        GetPublication().Schedule(scheduledAtUtc, timestamp);
        ApplyStateAdvance(transition.Step, transition.NextState, transition.LastSuccessfulState, timestamp);
    }

    public void MarkPublished(Guid workflowStepId, DateTimeOffset publishedAtUtc)
    {
        var timestamp = EnsureTouchable(publishedAtUtc);
        var transition = ValidateStateAdvance(workflowStepId, timestamp);
        if (transition.NextState != ProductionState.Published)
        {
            throw new DomainRuleViolationException("A production can only be published from the scheduled state.");
        }

        GetPublication().MarkPublished(timestamp);
        ApplyStateAdvance(transition.Step, transition.NextState, transition.LastSuccessfulState, timestamp);
    }

    public Approval RequestApproval(
        ApprovalGate gate,
        int artifactVersion,
        string requestedByUserId,
        DateTimeOffset requestedAtUtc)
    {
        var timestamp = EnsureTouchable(requestedAtUtc);
        EnsureArtifactVersionExists(gate, artifactVersion);
        if (ApprovalEntries.Any(approval =>
                approval.Gate == gate &&
                approval.ArtifactVersion == artifactVersion &&
                approval.Decision == ApprovalDecision.Pending))
        {
            throw new DomainRuleViolationException("An approval is already pending for this artifact version.");
        }

        var approval = new Approval(Id, gate, artifactVersion, requestedByUserId, timestamp);
        ApprovalEntries.Add(approval);
        Touch(timestamp);
        return approval;
    }

    public void DecideApproval(
        Guid approvalId,
        ApprovalDecision decision,
        string actorUserId,
        string? reason,
        DateTimeOffset decidedAtUtc)
    {
        var timestamp = EnsureTouchable(decidedAtUtc);
        var approval = GetApproval(approvalId);
        var resumeAfterApproval = decision == ApprovalDecision.Approved &&
                                  State == ProductionState.WaitingForApproval &&
                                  PendingApprovalId == approvalId;
        WorkflowStep? waitingStep = null;
        if (resumeAfterApproval)
        {
            EnsureApprovalIsCurrent(approval);
            if (ApprovalWaitResumeState is null || PendingApprovalWorkflowStepId is null)
            {
                throw new DomainRuleViolationException("The pending approval state is incomplete.");
            }

            waitingStep = GetWorkflowStep(PendingApprovalWorkflowStepId
                ?? throw new DomainRuleViolationException("The pending approval has no originating workflow step."));
            if (waitingStep.Status != WorkflowStepStatus.WaitingForApproval ||
                waitingStep.CompletedAtUtc is not { } waitingAt ||
                GetWorkflow(waitingStep.WorkflowExecutionId).Status != WorkflowExecutionStatus.WaitingForApproval ||
                timestamp < waitingAt)
            {
                throw new DomainRuleViolationException("The production is no longer waiting on this approval step.");
            }
        }

        switch (decision)
        {
            case ApprovalDecision.Approved:
                approval.Approve(actorUserId, reason, timestamp);
                break;
            case ApprovalDecision.Rejected:
                approval.Reject(actorUserId, reason ?? string.Empty, timestamp);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(decision), "Only approve or reject decisions can be recorded.");
        }

        if (resumeAfterApproval)
        {
            ResumeApprovalWait(approval, waitingStep!, timestamp);
        }

        Touch(timestamp);
    }

    /// <summary>
    /// Fails the workflow step that was paused awaiting the given approval after that approval was
    /// rejected. The domain does not model a distinct "rejected" workflow status; a rejection is
    /// therefore treated as a terminal, non-retryable step failure (EPIC-WF TASK-WF-08). Call this
    /// immediately after <see cref="DecideApproval"/> records an <see cref="ApprovalDecision.Rejected"/>
    /// decision for the same approval, within the same load/save cycle.
    /// </summary>
    /// <param name="executionId">The workflow execution owning the paused step.</param>
    /// <param name="stepId">The step that was waiting for the rejected approval.</param>
    /// <param name="approvalId">The approval that was rejected; must be the currently pending approval.</param>
    /// <param name="reason">A sanitized, user-safe summary of the rejection.</param>
    /// <param name="changedAtUtc">The UTC time of the rejection.</param>
    /// <returns>The immutable audit record for the rejection-triggered failure.</returns>
    /// <exception cref="DomainRuleViolationException">
    /// Thrown when the approval was not recorded as rejected, or the production is no longer waiting
    /// on this exact approval/step pair (for example, it was already cancelled).
    /// </exception>
    public ProductionStateTransition FailWorkflowStepAfterApprovalRejection(
        Guid executionId,
        Guid stepId,
        Guid approvalId,
        string reason,
        DateTimeOffset changedAtUtc)
    {
        var timestamp = EnsureTouchable(changedAtUtc);
        var approval = GetApproval(approvalId);
        if (approval.Decision != ApprovalDecision.Rejected)
        {
            throw new DomainRuleViolationException("Only a rejected approval can fail its waiting workflow step.");
        }

        if (State != ProductionState.WaitingForApproval ||
            PendingApprovalId != approvalId ||
            PendingApprovalWorkflowStepId != stepId)
        {
            throw new DomainRuleViolationException("The production is no longer waiting on this approval step.");
        }

        var resumeState = ApprovalWaitResumeState
            ?? throw new DomainRuleViolationException("The production has no state to resume after approval.");
        var normalizedReason = DomainGuard.RequiredText(reason, nameof(reason), 2048);
        var execution = GetWorkflow(executionId);
        var step = execution.GetStep(stepId);
        var transition = CreateStateTransition(
            ProductionState.WaitingForApproval,
            ProductionState.Failed,
            ProductionStateTransitionKind.ApprovalRejected,
            step.Id,
            null,
            approval.Id,
            normalizedReason,
            false,
            timestamp);
        execution.FailStepAfterApprovalRejection(step, normalizedReason, timestamp);
        FailedStage = resumeState;
        FailedWorkflowStepId = step.Id;
        FailureReason = normalizedReason;
        FailedAtUtc = timestamp;
        Retryable = false;
        State = ProductionState.Failed;
        ApprovalWaitResumeState = null;
        PendingApprovalId = null;
        PendingApprovalWorkflowStepId = null;
        StateTransitionEntries.Add(transition);
        Touch(timestamp);
        return transition;
    }

    public void InvalidateApprovals(
        ApprovalGate gate,
        int artifactVersion,
        string actorUserId,
        string reason,
        DateTimeOffset invalidatedAtUtc)
    {
        var timestamp = EnsureTouchable(invalidatedAtUtc);
        foreach (var approval in ApprovalEntries.Where(approval =>
                     approval.Gate == gate &&
                     approval.ArtifactVersion == artifactVersion &&
                     approval.Decision is ApprovalDecision.Pending or ApprovalDecision.Approved))
        {
            approval.Invalidate(reason, timestamp, actorUserId);
        }

        Touch(timestamp);
    }

    /// <summary>
    /// Advances the production by exactly one lifecycle stage using a completed workflow step as provenance.
    /// </summary>
    /// <param name="originatingWorkflowStepId">The completed workflow step that authorized the transition.</param>
    /// <param name="changedAtUtc">The UTC time of the transition.</param>
    /// <returns>The immutable audit record for the transition.</returns>
    public ProductionStateTransition AdvanceState(Guid originatingWorkflowStepId, DateTimeOffset changedAtUtc)
    {
        var timestamp = EnsureTouchable(changedAtUtc);
        var advance = ValidateStateAdvance(originatingWorkflowStepId, timestamp);
        return ApplyStateAdvance(advance.Step, advance.NextState, advance.LastSuccessfulState, timestamp);
    }

    public WorkflowExecution StartWorkflow(DateTimeOffset createdAtUtc)
    {
        var timestamp = EnsureTouchable(createdAtUtc);
        EnsureWorkCanStart();
        var execution = new WorkflowExecution(Id, timestamp);
        WorkflowEntries.Add(execution);
        Touch(timestamp);
        return execution;
    }

    public WorkflowStep StartWorkflowStep(
        Guid executionId,
        string key,
        DateTimeOffset startedAtUtc,
        Guid? inputAssetId)
    {
        var timestamp = EnsureTouchable(startedAtUtc);
        EnsureWorkCanStart();
        ValidateAssetReference(inputAssetId);
        var step = GetWorkflow(executionId).StartStep(key, timestamp, inputAssetId);
        Touch(timestamp);
        return step;
    }

    public void CompleteWorkflowStep(
        Guid executionId,
        Guid stepId,
        Guid? outputAssetId,
        DateTimeOffset completedAtUtc)
    {
        var timestamp = EnsureTouchable(completedAtUtc);
        EnsureWorkCanContinue();
        ValidateAssetReference(outputAssetId);
        var execution = GetWorkflow(executionId);
        execution.CompleteStep(execution.GetStep(stepId), outputAssetId, timestamp);
        Touch(timestamp);
    }

    /// <summary>
    /// Fails a running workflow step and moves its production to the failed state.
    /// </summary>
    /// <param name="executionId">The owning workflow execution.</param>
    /// <param name="stepId">The running workflow step that failed.</param>
    /// <param name="reason">A sanitized, user-safe summary without exception dumps, provider bodies, or secrets.</param>
    /// <param name="retryable">Whether the same workflow step can be retried.</param>
    /// <param name="failedAtUtc">The UTC time of failure.</param>
    public void FailWorkflowStep(
        Guid executionId,
        Guid stepId,
        string reason,
        bool retryable,
        DateTimeOffset failedAtUtc)
    {
        var timestamp = EnsureTouchable(failedAtUtc);
        EnsureWorkCanContinue();
        var normalizedReason = DomainGuard.RequiredText(reason, nameof(reason), 2048);
        var execution = GetWorkflow(executionId);
        var step = execution.GetStep(stepId);
        if (step.Status != WorkflowStepStatus.Running)
        {
            throw new DomainRuleViolationException("Only a running workflow step can fail.");
        }

        var previousState = State;
        var transition = CreateStateTransition(
            previousState,
            ProductionState.Failed,
            ProductionStateTransitionKind.Failed,
            step.Id,
            null,
            null,
            normalizedReason,
            retryable,
            timestamp);
        execution.FailStep(step, normalizedReason, retryable, timestamp);
        FailedStage = previousState;
        FailedWorkflowStepId = step.Id;
        FailureReason = normalizedReason;
        FailedAtUtc = timestamp;
        Retryable = retryable;
        State = ProductionState.Failed;
        StateTransitionEntries.Add(transition);
        Touch(timestamp);
    }

    /// <summary>
    /// Starts the next attempt of the production's retryable failed workflow step and resumes its stage.
    /// </summary>
    /// <param name="executionId">The workflow execution containing the failed attempt.</param>
    /// <param name="key">The exact key of the failed workflow step.</param>
    /// <param name="startedAtUtc">The UTC time at which the retry starts.</param>
    /// <param name="inputAssetId">An optional production-owned input asset.</param>
    /// <returns>The newly running workflow-step attempt.</returns>
    public WorkflowStep RetryFailedWorkflowStep(
        Guid executionId,
        string key,
        DateTimeOffset startedAtUtc,
        Guid? inputAssetId)
    {
        var timestamp = EnsureTouchable(startedAtUtc);
        if (State != ProductionState.Failed ||
            !Retryable ||
            FailedStage is not { } failedStage ||
            FailedWorkflowStepId is not { } failedStepId)
        {
            throw new DomainRuleViolationException("The production has no retryable failed workflow step.");
        }

        var stepKey = DomainGuard.RequiredText(key, nameof(key), 128);
        var execution = GetWorkflow(executionId);
        var failedStep = GetWorkflowStep(failedStepId);
        if (failedStep.WorkflowExecutionId != execution.Id ||
            failedStep.Status != WorkflowStepStatus.Failed ||
            !failedStep.Retryable ||
            failedStep.Key != stepKey ||
            execution.Steps
                .Where(candidate => candidate.Key == stepKey)
                .Max(candidate => candidate.AttemptNumber) != failedStep.AttemptNumber)
        {
            throw new DomainRuleViolationException("A retry must be the next attempt of the failed workflow step.");
        }

        ValidateAssetReference(inputAssetId);
        if (failedStep.CompletedAtUtc is { } failedAt && timestamp < failedAt)
        {
            throw new ArgumentException("The retry timestamp cannot precede the previous failure.", nameof(startedAtUtc));
        }

        var retry = execution.StartStep(stepKey, timestamp, inputAssetId);
        var transition = CreateStateTransition(
            ProductionState.Failed,
            failedStage,
            ProductionStateTransitionKind.Retried,
            retry.Id,
            failedStep.Id,
            null,
            null,
            false,
            timestamp);
        State = failedStage;
        FailedStage = null;
        FailedWorkflowStepId = null;
        FailureReason = null;
        FailedAtUtc = null;
        Retryable = false;
        StateTransitionEntries.Add(transition);
        Touch(timestamp);
        return retry;
    }

    /// <summary>
    /// Pauses the production and a running workflow step for a pending approval.
    /// </summary>
    /// <param name="executionId">The workflow execution to pause.</param>
    /// <param name="stepId">The running step awaiting the approval.</param>
    /// <param name="approvalId">The pending approval owned by this production.</param>
    /// <param name="waitingAtUtc">The UTC time at which progression paused.</param>
    /// <returns>The immutable audit record for the pause.</returns>
    public ProductionStateTransition WaitWorkflowStepForApproval(
        Guid executionId,
        Guid stepId,
        Guid approvalId,
        DateTimeOffset waitingAtUtc)
    {
        var timestamp = EnsureTouchable(waitingAtUtc);
        EnsureWorkCanContinue();
        var approval = GetApproval(approvalId);
        if (approval.Decision != ApprovalDecision.Pending)
        {
            throw new DomainRuleViolationException("Only a pending approval can pause production.");
        }

        EnsureApprovalIsCurrent(approval);
        var execution = GetWorkflow(executionId);
        var step = execution.GetStep(stepId);
        if (step.Status != WorkflowStepStatus.Running)
        {
            throw new DomainRuleViolationException("Only a running workflow step can wait for approval.");
        }

        var previousState = State;
        var transition = CreateStateTransition(
            previousState,
            ProductionState.WaitingForApproval,
            ProductionStateTransitionKind.ApprovalPaused,
            step.Id,
            null,
            approval.Id,
            null,
            false,
            timestamp);
        execution.WaitForApproval(step, timestamp);
        ApprovalWaitResumeState = previousState;
        PendingApprovalId = approval.Id;
        PendingApprovalWorkflowStepId = step.Id;
        State = ProductionState.WaitingForApproval;
        StateTransitionEntries.Add(transition);
        Touch(timestamp);
        return transition;
    }

    /// <summary>
    /// Cancels a production and every nonterminal workflow execution it owns.
    /// </summary>
    /// <param name="workflowStepId">The production-owned workflow step that initiated cancellation.</param>
    /// <param name="reason">A safe, user-facing cancellation summary.</param>
    /// <param name="cancelledAtUtc">The UTC time of cancellation.</param>
    /// <returns>The immutable audit record for the cancellation.</returns>
    public ProductionStateTransition CancelProduction(
        Guid workflowStepId,
        string reason,
        DateTimeOffset cancelledAtUtc)
    {
        var timestamp = EnsureTouchable(cancelledAtUtc);
        if (State is ProductionState.Published or ProductionState.Cancelled)
        {
            throw new DomainRuleViolationException("A published or cancelled production cannot be cancelled.");
        }

        var cancellationReason = DomainGuard.RequiredText(reason, nameof(reason), 2048);
        var step = GetWorkflowStep(workflowStepId);
        var previousState = State;
        var transition = CreateStateTransition(
            previousState,
            ProductionState.Cancelled,
            ProductionStateTransitionKind.Cancelled,
            step.Id,
            null,
            null,
            cancellationReason,
            false,
            timestamp);

        foreach (var execution in WorkflowEntries.Where(execution =>
                     execution.Status is not (WorkflowExecutionStatus.Completed or WorkflowExecutionStatus.Cancelled)))
        {
            execution.Cancel(timestamp);
        }

        CancelledFromState = previousState;
        CancelledAtUtc = timestamp;
        CancellationReason = cancellationReason;
        ApprovalWaitResumeState = null;
        PendingApprovalId = null;
        PendingApprovalWorkflowStepId = null;
        Retryable = false;
        State = ProductionState.Cancelled;
        StateTransitionEntries.Add(transition);
        Touch(timestamp);
        return transition;
    }

    public void CancelWorkflow(Guid executionId, DateTimeOffset cancelledAtUtc)
    {
        var timestamp = EnsureTouchable(cancelledAtUtc);
        GetWorkflow(executionId).Cancel(timestamp);
        Touch(timestamp);
    }

    public ResearchDocument GetResearchDocument(Guid documentId) =>
        ResearchEntries.SingleOrDefault(document => document.Id == documentId)
        ?? throw new DomainRuleViolationException("The research document does not belong to this production.");

    public Script GetScript(Guid scriptId) =>
        ScriptEntries.SingleOrDefault(script => script.Id == scriptId)
        ?? throw new DomainRuleViolationException("The script does not belong to this production.");

    public ProductionAsset GetAsset(Guid assetId) =>
        AssetEntries.SingleOrDefault(asset => asset.Id == assetId)
        ?? throw new DomainRuleViolationException("The asset does not belong to this production.");

    public VideoRender GetVideoRender(Guid renderId) =>
        VideoRenderEntries.SingleOrDefault(render => render.Id == renderId)
        ?? throw new DomainRuleViolationException("The video render does not belong to this production.");

    public Thumbnail GetThumbnail(Guid thumbnailId) =>
        ThumbnailEntries.SingleOrDefault(thumbnail => thumbnail.Id == thumbnailId)
        ?? throw new DomainRuleViolationException("The thumbnail does not belong to this production.");

    public PublicationMetadata GetMetadata(Guid metadataId) =>
        MetadataEntries.SingleOrDefault(metadata => metadata.Id == metadataId)
        ?? throw new DomainRuleViolationException("The publication metadata does not belong to this production.");

    public Approval GetApproval(Guid approvalId) =>
        ApprovalEntries.SingleOrDefault(approval => approval.Id == approvalId)
        ?? throw new DomainRuleViolationException("The approval does not belong to this production.");

    public WorkflowExecution GetWorkflow(Guid executionId) =>
        WorkflowEntries.SingleOrDefault(execution => execution.Id == executionId)
        ?? throw new DomainRuleViolationException("The workflow execution does not belong to this production.");

    private WorkflowStep GetWorkflowStep(Guid stepId) =>
        WorkflowEntries
            .SelectMany(execution => execution.Steps)
            .SingleOrDefault(step => step.Id == stepId)
        ?? throw new DomainRuleViolationException("The workflow step does not belong to this production.");

    private Publication GetPublication() =>
        Publication ?? throw new DomainRuleViolationException("The production has no publication record.");

    private void EnsureArtifactVersionExists(ApprovalGate gate, int artifactVersion)
    {
        DomainGuard.Positive(artifactVersion, nameof(artifactVersion));
        var exists = gate switch
        {
            ApprovalGate.Topic => artifactVersion == 1,
            ApprovalGate.Script => ScriptEntries.Any(script => script.VersionNumber == artifactVersion),
            ApprovalGate.Video => VideoRenderEntries.Any(render => render.VersionNumber == artifactVersion),
            ApprovalGate.Metadata => MetadataEntries.Any(metadata => metadata.VersionNumber == artifactVersion),
            _ => false
        };

        if (!exists)
        {
            throw new DomainRuleViolationException("The approval must reference an artifact version owned by this production.");
        }
    }

    private void EnsureApprovalIsCurrent(Approval approval)
    {
        var currentVersion = approval.Gate switch
        {
            ApprovalGate.Topic => 1,
            ApprovalGate.Script => ScriptEntries.Select(script => script.VersionNumber).DefaultIfEmpty(0).Max(),
            ApprovalGate.Video => VideoRenderEntries.Select(render => render.VersionNumber).DefaultIfEmpty(0).Max(),
            ApprovalGate.Metadata => MetadataEntries.Select(metadata => metadata.VersionNumber).DefaultIfEmpty(0).Max(),
            _ => 0
        };

        if (approval.ArtifactVersion != currentVersion)
        {
            throw new DomainRuleViolationException("An approval for an outdated artifact version cannot resume production.");
        }
    }

    private void ValidateAssetReference(Guid? assetId)
    {
        if (assetId is { } id && AssetEntries.All(asset => asset.Id != id))
        {
            throw new DomainRuleViolationException("A workflow step can only reference assets owned by this production.");
        }
    }

    private (WorkflowStep Step, ProductionState NextState, ProductionState LastSuccessfulState) ValidateStateAdvance(
        Guid workflowStepId,
        DateTimeOffset changedAtUtc)
    {
        EnsureWorkCanContinue();
        var nextState = GetNextState(State);
        var step = GetWorkflowStep(workflowStepId);
        if (step.Status != WorkflowStepStatus.Succeeded ||
            step.CompletedAtUtc is not { } completedAt ||
            completedAt > changedAtUtc)
        {
            throw new DomainRuleViolationException("A production can advance only from a completed workflow step.");
        }

        var lastSuccessfulState = nextState == ProductionState.Published ? nextState : State;
        return (step, nextState, lastSuccessfulState);
    }

    private ProductionStateTransition ApplyStateAdvance(
        WorkflowStep step,
        ProductionState nextState,
        ProductionState lastSuccessfulState,
        DateTimeOffset changedAtUtc)
    {
        var transition = CreateStateTransition(
            State,
            nextState,
            ProductionStateTransitionKind.Advanced,
            step.Id,
            null,
            null,
            null,
            false,
            changedAtUtc,
            lastSuccessfulState);
        State = nextState;
        LastSuccessfulState = lastSuccessfulState;
        StateTransitionEntries.Add(transition);
        Touch(changedAtUtc);
        return transition;
    }

    private ProductionStateTransition CreateStateTransition(
        ProductionState fromState,
        ProductionState toState,
        ProductionStateTransitionKind kind,
        Guid workflowStepId,
        Guid? relatedWorkflowStepId,
        Guid? approvalId,
        string? reason,
        bool retryable,
        DateTimeOffset changedAtUtc,
        ProductionState? lastSuccessfulState = null) =>
        new(
            Id,
            fromState,
            toState,
            lastSuccessfulState ?? LastSuccessfulState,
            kind,
            workflowStepId,
            relatedWorkflowStepId,
            approvalId,
            reason,
            retryable,
            changedAtUtc,
            checked(Version + 1));

    private void ResumeApprovalWait(Approval approval, WorkflowStep step, DateTimeOffset changedAtUtc)
    {
        var resumeState = ApprovalWaitResumeState
            ?? throw new DomainRuleViolationException("The production has no state to resume after approval.");
        var transition = CreateStateTransition(
            ProductionState.WaitingForApproval,
            resumeState,
            ProductionStateTransitionKind.ApprovalResumed,
            step.Id,
            null,
            approval.Id,
            null,
            false,
            changedAtUtc);
        GetWorkflow(step.WorkflowExecutionId).ResumeAfterApproval(step, changedAtUtc);
        State = resumeState;
        ApprovalWaitResumeState = null;
        PendingApprovalId = null;
        PendingApprovalWorkflowStepId = null;
        StateTransitionEntries.Add(transition);
    }

    private void EnsureWorkCanStart()
    {
        if (!IsActiveStage(State))
        {
            throw new DomainRuleViolationException("Workflow work cannot start while the production is not active.");
        }
    }

    private void EnsureWorkCanContinue()
    {
        if (!IsActiveStage(State))
        {
            throw new DomainRuleViolationException("The production cannot advance from its current state.");
        }
    }

    private static bool IsActiveStage(ProductionState state) =>
        state is ProductionState.Idea or
            ProductionState.Researching or
            ProductionState.ScriptDraft or
            ProductionState.ScriptReview or
            ProductionState.ScriptReady or
            ProductionState.Rendering or
            ProductionState.VideoReady or
            ProductionState.MetadataReady or
            ProductionState.Uploading or
            ProductionState.Scheduled;

    private static ProductionState GetNextState(ProductionState state) =>
        state switch
        {
            ProductionState.Idea => ProductionState.Researching,
            ProductionState.Researching => ProductionState.ScriptDraft,
            ProductionState.ScriptDraft => ProductionState.ScriptReview,
            ProductionState.ScriptReview => ProductionState.ScriptReady,
            ProductionState.ScriptReady => ProductionState.Rendering,
            ProductionState.Rendering => ProductionState.VideoReady,
            ProductionState.VideoReady => ProductionState.MetadataReady,
            ProductionState.MetadataReady => ProductionState.Uploading,
            ProductionState.Uploading => ProductionState.Scheduled,
            ProductionState.Scheduled => ProductionState.Published,
            _ => throw new DomainRuleViolationException("The production has no valid next lifecycle state.")
        };

    private DateTimeOffset EnsureTouchable(DateTimeOffset changedAtUtc)
    {
        var timestamp = DomainGuard.Utc(changedAtUtc, nameof(changedAtUtc));
        if (timestamp < UpdatedAtUtc)
        {
            throw new ArgumentException("The update timestamp cannot precede the previous update.", nameof(changedAtUtc));
        }

        if (Version == long.MaxValue)
        {
            throw new DomainRuleViolationException("The production concurrency version is exhausted.");
        }

        return timestamp;
    }

    private void Touch(DateTimeOffset changedAtUtc)
    {
        UpdatedAtUtc = EnsureTouchable(changedAtUtc);
        Version = checked(Version + 1);
    }

    private static void EnsureValidDisclosure(AiDisclosureLevel disclosure)
    {
        if (!Enum.IsDefined(disclosure))
        {
            throw new ArgumentOutOfRangeException(nameof(disclosure));
        }
    }
}
