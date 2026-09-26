namespace AutoCast.Application.Planning;

/// <summary>
/// Manages the review lifecycle of a channel's content ideas: listing, editing, rejecting, and
/// regenerating (TASK-PLAN-04, FR-PLAN-04). Accepting/scheduling an idea into a Production is
/// handled separately by <see cref="IProductionSchedulingService"/> (TASK-PLAN-05).
/// </summary>
public interface IContentIdeaService
{
    /// <summary>
    /// Retrieves every idea for a channel, most recently created first.
    /// </summary>
    /// <param name="channelId">The channel whose ideas to list.</param>
    /// <param name="actorUserId">The identifier of the user performing the read; must own the channel.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    Task<IReadOnlyList<ContentIdeaSnapshot>> GetIdeasAsync(
        Guid channelId,
        string actorUserId,
        CancellationToken cancellationToken);

    /// <summary>
    /// Edits an idea's details. Ideas already in production or rejected cannot be edited.
    /// </summary>
    /// <param name="channelId">The channel that owns the idea.</param>
    /// <param name="actorUserId">The identifier of the user performing the change; must own the channel.</param>
    /// <param name="ideaId">The idea to edit.</param>
    /// <param name="topic">The updated topic.</param>
    /// <param name="angle">The updated angle.</param>
    /// <param name="rationale">The updated rationale.</param>
    /// <param name="targetAudience">The updated target audience.</param>
    /// <param name="expectedDurationSeconds">The updated expected duration, in seconds.</param>
    /// <param name="nowUtc">The current UTC instant.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    Task<ContentIdeaSnapshot> EditIdeaAsync(
        Guid channelId,
        string actorUserId,
        Guid ideaId,
        string topic,
        string angle,
        string rationale,
        string targetAudience,
        int expectedDurationSeconds,
        DateTimeOffset nowUtc,
        CancellationToken cancellationToken);

    /// <summary>
    /// Rejects an idea. Rejection never enqueues production work. When <paramref name="reason"/>
    /// is supplied, it is retained as a channel memory (<c>AvoidTopic</c>) so future topic
    /// generation can learn from it.
    /// </summary>
    /// <param name="channelId">The channel that owns the idea.</param>
    /// <param name="actorUserId">The identifier of the user performing the change; must own the channel.</param>
    /// <param name="ideaId">The idea to reject.</param>
    /// <param name="reason">An optional human-readable rejection reason.</param>
    /// <param name="nowUtc">The current UTC instant.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    Task<ContentIdeaSnapshot> RejectIdeaAsync(
        Guid channelId,
        string actorUserId,
        Guid ideaId,
        string? reason,
        DateTimeOffset nowUtc,
        CancellationToken cancellationToken);

    /// <summary>
    /// Rejects an existing idea and generates a fresh replacement in one operation. The reason, if
    /// supplied, is retained the same way as <see cref="RejectIdeaAsync"/>.
    /// </summary>
    /// <param name="channelId">The channel that owns the idea.</param>
    /// <param name="actorUserId">The identifier of the user performing the change; must own the channel.</param>
    /// <param name="ideaId">The idea to replace.</param>
    /// <param name="reason">An optional human-readable reason for regenerating.</param>
    /// <param name="nowUtc">The current UTC instant.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// The generation outcome for the replacement idea; the original idea is rejected regardless
    /// of whether generating a replacement succeeds, so the operator is never left with two active
    /// drafts.
    /// </returns>
    Task<TopicGenerationOutcome> RegenerateIdeaAsync(
        Guid channelId,
        string actorUserId,
        Guid ideaId,
        string? reason,
        DateTimeOffset nowUtc,
        CancellationToken cancellationToken);
}
