using AutoCast.Domain.Enums;
using AutoCast.Domain.Productions;

namespace AutoCast.Application.Media;

/// <summary>A read-only, authorization-safe projection of one scene's render progress for the Production detail page (TASK-MEDIA-10).</summary>
public sealed record SceneRenderSummary
{
    public required Guid SceneId { get; init; }
    public required int Order { get; init; }
    public required string Prompt { get; init; }
    public required int DurationSeconds { get; init; }
    public required SceneRenderStatus Status { get; init; }
    public required int AttemptCount { get; init; }
    public string? FailureReason { get; init; }

    /// <summary>The relative download/preview URL for this scene's clip, once completed; otherwise <see langword="null"/>.</summary>
    public string? ClipPreviewUrl { get; init; }

    public DateTimeOffset? SubmittedAtUtc { get; init; }
    public DateTimeOffset? CompletedAtUtc { get; init; }
}

/// <summary>A read-only projection of one persisted <c>VideoValidationFinding</c> for the Production detail page.</summary>
public sealed record VideoValidationFindingSummary
{
    public required VideoValidationFindingKind Kind { get; init; }
    public required string Message { get; init; }
    public Guid? SceneId { get; init; }
    public required DateTimeOffset CreatedAtUtc { get; init; }
}

/// <summary>
/// A read-only, authorization-safe snapshot of a production's current video render - per-scene
/// progress, the assembled final video (if any), and its most recent validation outcome - for the
/// Production detail page (TASK-MEDIA-10).
/// </summary>
public sealed record ProductionRenderStatus
{
    public required Guid ProductionId { get; init; }
    public Guid? VideoRenderId { get; init; }
    public int? RenderVersionNumber { get; init; }
    public VideoRenderStatus? RenderStatus { get; init; }
    public string? RenderFailureReason { get; init; }
    public required IReadOnlyList<SceneRenderSummary> Scenes { get; init; }
    public bool? LastValidationPassed { get; init; }
    public DateTimeOffset? LastValidatedAtUtc { get; init; }
    public required IReadOnlyList<VideoValidationFindingSummary> ValidationFindings { get; init; }

    /// <summary>The relative download/preview URL for the assembled final video, once one exists; otherwise <see langword="null"/>.</summary>
    public string? FinalVideoPreviewUrl { get; init; }
}

/// <summary>
/// Reads a production's current video-render progress on behalf of an authenticated user, enforcing
/// the same "a user can only reach productions under a Channel they own" rule - and the same
/// indistinguishable-not-found authorization pattern - as
/// <c>ChannelService</c>/<c>Storage.ProductionAssetBrowserService</c>
/// (<see cref="Abstractions.ProductionNotFoundException"/>).
/// </summary>
public interface IProductionRenderStatusService
{
    /// <summary>
    /// Reads the current video render's per-scene progress, output, and most recent validation
    /// outcome for a production.
    /// </summary>
    /// <param name="productionId">The production to read render status for.</param>
    /// <param name="actorUserId">The acting user's identifier.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// The production's current render status; every render-specific field is <see langword="null"/>
    /// (and <see cref="ProductionRenderStatus.Scenes"/>/<see cref="ProductionRenderStatus.ValidationFindings"/>
    /// empty) when no <c>VideoRender</c> exists yet - an explicit empty state, not an error.
    /// </returns>
    /// <exception cref="Abstractions.ProductionNotFoundException">
    /// No production with this identifier is visible to <paramref name="actorUserId"/> (missing or not owned).
    /// </exception>
    Task<ProductionRenderStatus> GetRenderStatusAsync(Guid productionId, string actorUserId, CancellationToken cancellationToken);
}
