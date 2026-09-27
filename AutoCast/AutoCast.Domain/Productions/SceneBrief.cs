using AutoCast.Domain.Common;
using AutoCast.Domain.Enums;

namespace AutoCast.Domain.Productions;

public sealed class SceneBrief
{
    private SceneBrief()
    {
        Prompt = null!;
    }

    internal SceneBrief(
        Guid productionId,
        Guid videoRenderId,
        Guid scriptId,
        Guid scriptSectionId,
        int order,
        int durationSeconds,
        string prompt)
    {
        Id = Guid.NewGuid();
        ProductionId = productionId;
        VideoRenderId = videoRenderId;
        ScriptId = scriptId;
        ScriptSectionId = scriptSectionId;
        Order = DomainGuard.Positive(order, nameof(order));
        DurationSeconds = DomainGuard.Positive(durationSeconds, nameof(durationSeconds));
        Prompt = DomainGuard.RequiredText(prompt, nameof(prompt), 4096);
        Status = SceneRenderStatus.Pending;
        AttemptCount = 0;
    }

    public Guid Id { get; private set; }
    public Guid ProductionId { get; private set; }
    public Guid VideoRenderId { get; private set; }
    public Guid ScriptId { get; private set; }
    public Guid ScriptSectionId { get; private set; }
    public int Order { get; private set; }
    public int DurationSeconds { get; private set; }
    public string Prompt { get; private set; }
    public Guid? ClipAssetId { get; private set; }

    /// <summary>The remote render job identifier last submitted for this scene, or <see langword="null"/> before any submission (EPIC-MEDIA TASK-MEDIA-04).</summary>
    public string? RemoteJobId { get; private set; }

    /// <summary>This scene's own render lifecycle status, tracked independently of the owning render's rollup <see cref="VideoRender.Status"/>.</summary>
    public SceneRenderStatus Status { get; private set; }

    /// <summary>A secret-free, human-readable reason for the most recent failure, or <see langword="null"/> when the scene has never failed.</summary>
    public string? FailureReason { get; private set; }

    /// <summary>The number of render jobs submitted for this scene so far, used to enforce DISC-07's per-scene cost cap.</summary>
    public int AttemptCount { get; private set; }

    public DateTimeOffset? SubmittedAtUtc { get; private set; }
    public DateTimeOffset? CompletedAtUtc { get; private set; }
    public DateTimeOffset? FailedAtUtc { get; private set; }

    internal void AttachClip(ProductionAsset asset)
    {
        ArgumentNullException.ThrowIfNull(asset);
        if (asset.ProductionId != ProductionId ||
            asset.Kind != Enums.ProductionAssetKind.SceneClip ||
            asset.SceneId != Id)
        {
            throw new DomainRuleViolationException("A scene can only reference its own production's scene-clip asset.");
        }

        if (ClipAssetId is { } existingId && existingId != asset.Id)
        {
            throw new DomainRuleViolationException("A scene clip can only be replaced by a new scene version.");
        }

        ClipAssetId = asset.Id;
    }

    /// <summary>
    /// Records that a remote render job was submitted for this scene (TASK-MEDIA-04). Idempotent
    /// when redelivered with the identical <paramref name="remoteJobId"/> while still in flight; a
    /// retry after a prior failure is expected to carry a *different* job id (a fresh remote
    /// submission), which replaces the stale one and starts a new attempt.
    /// </summary>
    internal void Submit(string remoteJobId, DateTimeOffset submittedAtUtc)
    {
        var jobId = DomainGuard.RequiredText(remoteJobId, nameof(remoteJobId), 512);
        if (Status is SceneRenderStatus.Submitted or SceneRenderStatus.Running)
        {
            if (RemoteJobId == jobId)
            {
                return;
            }

            throw new DomainRuleViolationException("A scene's render job identifier cannot be replaced while a submission is in flight.");
        }

        if (Status is not (SceneRenderStatus.Pending or SceneRenderStatus.Failed))
        {
            throw new DomainRuleViolationException("Only a pending or failed scene can be submitted for rendering.");
        }

        var submittedAt = DomainGuard.Utc(submittedAtUtc, nameof(submittedAtUtc));
        RemoteJobId = jobId;
        SubmittedAtUtc = submittedAt;
        Status = SceneRenderStatus.Submitted;
        AttemptCount++;
        FailureReason = null;
        FailedAtUtc = null;
    }

    /// <summary>Records that the submitted remote render job has started running (TASK-MEDIA-05).</summary>
    internal void MarkRunning(DateTimeOffset changedAtUtc)
    {
        if (RemoteJobId is null || Status is not (SceneRenderStatus.Submitted or SceneRenderStatus.Running))
        {
            throw new DomainRuleViolationException("A submitted scene is required before polling can mark it running.");
        }

        DomainGuard.Utc(changedAtUtc, nameof(changedAtUtc));
        Status = SceneRenderStatus.Running;
    }

    /// <summary>
    /// Records that this scene's render completed successfully (TASK-MEDIA-06). Requires
    /// <see cref="ClipAssetId"/> to already be set via <see cref="AttachClip"/>, so a scene can
    /// never be marked completed without its clip.
    /// </summary>
    internal void MarkCompleted(DateTimeOffset completedAtUtc)
    {
        if (RemoteJobId is null || Status is not (SceneRenderStatus.Submitted or SceneRenderStatus.Running))
        {
            throw new DomainRuleViolationException("Only an actively submitted scene can be completed.");
        }

        if (ClipAssetId is null)
        {
            throw new DomainRuleViolationException("A scene must have its clip attached before it can be marked completed.");
        }

        CompletedAtUtc = DomainGuard.Utc(completedAtUtc, nameof(completedAtUtc));
        Status = SceneRenderStatus.Completed;
        FailureReason = null;
        FailedAtUtc = null;
    }

    /// <summary>
    /// Records that this scene's render failed - whether reported by the provider, timed out
    /// (DISC-07's 20-minute stalled-render guardrail), or exhausted its attempt cap
    /// (DISC-07's 3-attempt cost cap). A failed scene remains eligible for another
    /// <see cref="Submit"/> unless the caller has independently decided its attempt cap is
    /// exhausted, which this method does not itself enforce (see <c>MediaOptions.MaxAttemptsPerScene</c>).
    /// </summary>
    internal void MarkFailed(string reason, DateTimeOffset failedAtUtc)
    {
        if (Status == SceneRenderStatus.Completed)
        {
            throw new DomainRuleViolationException("A completed scene cannot be marked failed.");
        }

        FailureReason = DomainGuard.RequiredText(reason, nameof(reason), 2048);
        FailedAtUtc = DomainGuard.Utc(failedAtUtc, nameof(failedAtUtc));
        Status = SceneRenderStatus.Failed;
    }
}
