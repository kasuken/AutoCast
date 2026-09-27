using AutoCast.Application.Abstractions;
using AutoCast.Domain.Productions;

namespace AutoCast.Application.Media;

/// <summary>Default <see cref="IProductionRenderStatusService"/> implementation.</summary>
public sealed class ProductionRenderStatusService(
    IWorkflowExecutionRepository workflowExecutionRepository,
    IChannelRepository channelRepository) : IProductionRenderStatusService
{
    private readonly IWorkflowExecutionRepository _workflowExecutionRepository =
        workflowExecutionRepository ?? throw new ArgumentNullException(nameof(workflowExecutionRepository));

    private readonly IChannelRepository _channelRepository =
        channelRepository ?? throw new ArgumentNullException(nameof(channelRepository));

    /// <inheritdoc />
    public async Task<ProductionRenderStatus> GetRenderStatusAsync(
        Guid productionId, string actorUserId, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(actorUserId);

        var production = await _workflowExecutionRepository
            .FindByProductionIdAsync(productionId, cancellationToken)
            .ConfigureAwait(false);
        if (production is null)
        {
            throw new ProductionNotFoundException();
        }

        var channel = await _channelRepository.FindAsync(production.ChannelId, cancellationToken).ConfigureAwait(false);
        if (channel is null || !string.Equals(channel.OwnerUserId, actorUserId, StringComparison.Ordinal))
        {
            throw new ProductionNotFoundException();
        }

        var render = production.VideoRenders.OrderByDescending(candidate => candidate.VersionNumber).FirstOrDefault();
        if (render is null)
        {
            return new ProductionRenderStatus { ProductionId = production.Id, Scenes = [], ValidationFindings = [] };
        }

        var scenes = render.Scenes
            .OrderBy(scene => scene.Order)
            .Select(scene => new SceneRenderSummary
            {
                SceneId = scene.Id,
                Order = scene.Order,
                Prompt = scene.Prompt,
                DurationSeconds = scene.DurationSeconds,
                Status = scene.Status,
                AttemptCount = scene.AttemptCount,
                FailureReason = scene.FailureReason,
                ClipPreviewUrl = scene.ClipAssetId is { } clipAssetId ? DownloadUrl(production.Id, clipAssetId) : null,
                SubmittedAtUtc = scene.SubmittedAtUtc,
                CompletedAtUtc = scene.CompletedAtUtc
            })
            .ToList();

        var findings = render.ValidationFindings
            .OrderBy(finding => finding.CreatedAtUtc)
            .Select(finding => new VideoValidationFindingSummary
            {
                Kind = finding.Kind,
                Message = finding.Message,
                SceneId = finding.SceneId,
                CreatedAtUtc = finding.CreatedAtUtc
            })
            .ToList();

        return new ProductionRenderStatus
        {
            ProductionId = production.Id,
            VideoRenderId = render.Id,
            RenderVersionNumber = render.VersionNumber,
            RenderStatus = render.Status,
            RenderFailureReason = render.FailureReason,
            Scenes = scenes,
            LastValidationPassed = render.LastValidationPassed,
            LastValidatedAtUtc = render.LastValidatedAtUtc,
            ValidationFindings = findings,
            FinalVideoPreviewUrl = render.OutputAssetId is { } outputAssetId ? DownloadUrl(production.Id, outputAssetId) : null
        };
    }

    private static string DownloadUrl(Guid productionId, Guid assetId) => $"/api/assets/{productionId}/{assetId}/download";
}
