using AutoCast.Domain.Common;
using AutoCast.Domain.Enums;

namespace AutoCast.Domain.Productions;

public sealed class VideoRender
{
    private VideoRender()
    {
        ProviderName = null!;
    }

    internal VideoRender(Guid productionId, int versionNumber, string providerName, DateTimeOffset createdAtUtc)
    {
        Id = Guid.NewGuid();
        ProductionId = productionId;
        VersionNumber = DomainGuard.Positive(versionNumber, nameof(versionNumber));
        ProviderName = DomainGuard.RequiredText(providerName, nameof(providerName), 128);
        CreatedAtUtc = DomainGuard.Utc(createdAtUtc, nameof(createdAtUtc));
        Status = VideoRenderStatus.Created;
    }

    public Guid Id { get; private set; }
    public Guid ProductionId { get; private set; }
    public int VersionNumber { get; private set; }
    public string ProviderName { get; private set; }
    public string? RemoteJobId { get; private set; }
    public VideoRenderStatus Status { get; private set; }
    public string? FailureReason { get; private set; }
    public DateTimeOffset CreatedAtUtc { get; private set; }
    public DateTimeOffset? SubmittedAtUtc { get; private set; }
    public DateTimeOffset? CompletedAtUtc { get; private set; }
    public DateTimeOffset? FailedAtUtc { get; private set; }
    public DateTimeOffset? CancelledAtUtc { get; private set; }
    public Guid? OutputAssetId { get; private set; }

    /// <summary>Whether the most recent final-video validation (TASK-MEDIA-09) passed; <see langword="null"/> before any validation has run.</summary>
    public bool? LastValidationPassed { get; private set; }

    /// <summary>The UTC time of the most recent final-video validation; <see langword="null"/> before any validation has run.</summary>
    public DateTimeOffset? LastValidatedAtUtc { get; private set; }

    /// <summary>
    /// The assembled video's actual measured duration, in whole seconds, as reported by the most
    /// recent final-video validation (TASK-MEDIA-09); <see langword="null"/> before any validation
    /// has run, or when the validating provider could not determine a duration. This is the
    /// authoritative duration used to derive chapter timing (TASK-META-05) - never the pre-render
    /// DISC-02 word-count estimate.
    /// </summary>
    public int? ActualDurationSeconds { get; private set; }

    private List<SceneBrief> SceneEntries { get; set; } = [];
    private List<VideoValidationFinding> ValidationFindingEntries { get; set; } = [];

    public IReadOnlyCollection<SceneBrief> Scenes => SceneEntries.AsReadOnly();

    /// <summary>The findings from the most recent final-video validation (TASK-MEDIA-09); replaced, not accumulated, on each validation.</summary>
    public IReadOnlyCollection<VideoValidationFinding> ValidationFindings => ValidationFindingEntries.AsReadOnly();

    internal SceneBrief AddScene(
        Script script,
        Guid scriptSectionId,
        int order,
        int durationSeconds,
        string prompt)
    {
        ArgumentNullException.ThrowIfNull(script);
        if (script.ProductionId != ProductionId ||
            script.Status != ScriptStatus.Ready ||
            script.Sections.All(section => section.Id != scriptSectionId))
        {
            throw new DomainRuleViolationException("A scene must reference a section in a ready script for this production.");
        }

        if (SceneEntries.Any(scene => scene.Order == order || scene.ScriptSectionId == scriptSectionId))
        {
            throw new DomainRuleViolationException("A render cannot contain duplicate scene order or script-section links.");
        }

        if (order != SceneEntries.Count + 1)
        {
            throw new DomainRuleViolationException("Scenes must have consecutive, one-based ordering.");
        }

        var scene = new SceneBrief(
            ProductionId,
            Id,
            script.Id,
            scriptSectionId,
            order,
            durationSeconds,
            prompt);
        SceneEntries.Add(scene);
        return scene;
    }

    internal void AttachClip(Guid sceneId, ProductionAsset asset)
    {
        GetScene(sceneId).AttachClip(asset);
    }

    /// <summary>Submits (or idempotently re-acknowledges) a remote render job for one scene (TASK-MEDIA-04).</summary>
    internal void SubmitScene(Guid sceneId, string remoteJobId, DateTimeOffset submittedAtUtc) =>
        GetScene(sceneId).Submit(remoteJobId, submittedAtUtc);

    /// <summary>Records that one scene's remote render job has started running (TASK-MEDIA-05).</summary>
    internal void MarkSceneRunning(Guid sceneId, DateTimeOffset changedAtUtc) =>
        GetScene(sceneId).MarkRunning(changedAtUtc);

    /// <summary>Records that one scene's render completed; its clip must already be attached (TASK-MEDIA-06).</summary>
    internal void MarkSceneCompleted(Guid sceneId, DateTimeOffset completedAtUtc) =>
        GetScene(sceneId).MarkCompleted(completedAtUtc);

    /// <summary>Records that one scene's render failed (TASK-MEDIA-05/06).</summary>
    internal void MarkSceneFailed(Guid sceneId, string reason, DateTimeOffset failedAtUtc) =>
        GetScene(sceneId).MarkFailed(reason, failedAtUtc);

    private SceneBrief GetScene(Guid sceneId) =>
        SceneEntries.SingleOrDefault(candidate => candidate.Id == sceneId)
            ?? throw new DomainRuleViolationException("The scene does not belong to this render.");

    internal void Submit(string remoteJobId, DateTimeOffset submittedAtUtc)
    {
        var jobId = DomainGuard.RequiredText(remoteJobId, nameof(remoteJobId), 512);
        if (RemoteJobId is not null)
        {
            if (RemoteJobId != jobId)
            {
                throw new DomainRuleViolationException("A render job identifier cannot be replaced.");
            }

            return;
        }

        if (Status is not (VideoRenderStatus.Created or VideoRenderStatus.Failed))
        {
            throw new DomainRuleViolationException("Only a new or failed render can be submitted.");
        }

        var submittedAt = DomainGuard.Utc(submittedAtUtc, nameof(submittedAtUtc));
        if (submittedAt < CreatedAtUtc)
        {
            throw new ArgumentException("The submission timestamp cannot precede render creation.", nameof(submittedAtUtc));
        }

        RemoteJobId = jobId;
        SubmittedAtUtc = submittedAt;
        Status = VideoRenderStatus.Submitted;
        FailureReason = null;
        FailedAtUtc = null;
    }

    internal void MarkRunning(DateTimeOffset changedAtUtc)
    {
        if (RemoteJobId is null || Status is not (VideoRenderStatus.Submitted or VideoRenderStatus.Running))
        {
            throw new DomainRuleViolationException("A submitted render is required before polling can begin.");
        }

        EnsureNotBeforeSubmission(changedAtUtc);
        Status = VideoRenderStatus.Running;
    }

    internal void MarkCompleted(Guid outputAssetId, DateTimeOffset completedAtUtc)
    {
        // Per-scene submission/polling (EPIC-MEDIA TASK-MEDIA-04/05) tracks each scene's own remote
        // job independently on SceneBrief; this render-level RemoteJobId/Status no longer transitions
        // through Submitted/Running for a whole render (there is no single render-level remote job
        // any more), so completion is gated only on "every scene has its clip attached" (checked
        // below) plus not already being a terminal outcome - not on the now-unused render-level
        // Submitted/Running state.
        if (Status is VideoRenderStatus.Completed or VideoRenderStatus.Cancelled)
        {
            throw new DomainRuleViolationException("A completed or cancelled render cannot be completed again.");
        }

        if (outputAssetId == Guid.Empty)
        {
            throw new ArgumentException("A completed render must reference its output asset.", nameof(outputAssetId));
        }

        if (SceneEntries.Count == 0 || SceneEntries.Any(scene => scene.ClipAssetId is null))
        {
            throw new DomainRuleViolationException("A completed render requires a clip for every scene.");
        }

        CompletedAtUtc = EnsureNotBeforeSubmission(completedAtUtc);
        OutputAssetId = outputAssetId;
        Status = VideoRenderStatus.Completed;
        FailureReason = null;
        FailedAtUtc = null;
    }

    internal void MarkFailed(string reason, DateTimeOffset failedAtUtc)
    {
        if (Status is VideoRenderStatus.Completed or VideoRenderStatus.Cancelled)
        {
            throw new DomainRuleViolationException("A completed or cancelled render cannot be failed.");
        }

        var failureReason = DomainGuard.RequiredText(reason, nameof(reason), 2048);
        var failedAt = EnsureNotBeforeSubmission(failedAtUtc);
        Status = VideoRenderStatus.Failed;
        FailureReason = failureReason;
        FailedAtUtc = failedAt;
    }

    /// <summary>
    /// Records the outcome of a final-video validation pass (TASK-MEDIA-09), replacing any prior
    /// findings with this attempt's - a failed validation never advances the owning production and
    /// never discards the render's clips; it only leaves a diagnosable record here.
    /// </summary>
    internal void RecordValidation(
        bool isValid, IEnumerable<VideoValidationFindingDraft> findings, DateTimeOffset validatedAtUtc, int? actualDurationSeconds = null)
    {
        if (Status != VideoRenderStatus.Completed)
        {
            throw new DomainRuleViolationException("Only a completed render can be validated.");
        }

        ArgumentNullException.ThrowIfNull(findings);
        var validatedAt = EnsureNotBeforeSubmission(validatedAtUtc);
        if (CompletedAtUtc is { } completedAt && validatedAt < completedAt)
        {
            throw new ArgumentException("The validation timestamp cannot precede the render's completion.", nameof(validatedAtUtc));
        }

        var drafts = findings.ToArray();
        if (drafts.Any(draft =>
                draft.SceneId is { } sceneId && SceneEntries.All(scene => scene.Id != sceneId)))
        {
            throw new DomainRuleViolationException("A validation finding must reference a scene owned by this render.");
        }

        ValidationFindingEntries.Clear();
        foreach (var draft in drafts)
        {
            ValidationFindingEntries.Add(new VideoValidationFinding(Id, draft.Kind, draft.Message, draft.SceneId, validatedAt));
        }

        if (actualDurationSeconds is < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(actualDurationSeconds), actualDurationSeconds, "The actual duration cannot be negative.");
        }

        LastValidationPassed = isValid;
        LastValidatedAtUtc = validatedAt;
        ActualDurationSeconds = actualDurationSeconds;
    }

    internal void Cancel(DateTimeOffset cancelledAtUtc)
    {
        if (Status is VideoRenderStatus.Completed or VideoRenderStatus.Cancelled)
        {
            throw new DomainRuleViolationException("A completed or cancelled render cannot be cancelled.");
        }

        var cancelledAt = EnsureNotBeforeSubmission(cancelledAtUtc);
        Status = VideoRenderStatus.Cancelled;
        CancelledAtUtc = cancelledAt;
    }

    private DateTimeOffset EnsureNotBeforeSubmission(DateTimeOffset timestamp)
    {
        var value = DomainGuard.Utc(timestamp, nameof(timestamp));
        if (value < (SubmittedAtUtc ?? CreatedAtUtc))
        {
            throw new ArgumentException("The render update timestamp cannot precede submission.", nameof(timestamp));
        }

        return value;
    }
}
