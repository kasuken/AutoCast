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

    private List<SceneBrief> SceneEntries { get; set; } = [];

    public IReadOnlyCollection<SceneBrief> Scenes => SceneEntries.AsReadOnly();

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
        var scene = SceneEntries.SingleOrDefault(candidate => candidate.Id == sceneId)
            ?? throw new DomainRuleViolationException("The scene does not belong to this render.");
        scene.AttachClip(asset);
    }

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
        if (RemoteJobId is null || Status is not (VideoRenderStatus.Submitted or VideoRenderStatus.Running))
        {
            throw new DomainRuleViolationException("Only an active render can be completed.");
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
