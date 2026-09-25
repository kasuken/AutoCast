using AutoCast.Domain.Common;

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
}
