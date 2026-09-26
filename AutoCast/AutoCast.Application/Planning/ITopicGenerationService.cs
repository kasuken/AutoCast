namespace AutoCast.Application.Planning;

/// <summary>
/// Generates a new content idea from a channel's strategy, calendar, and prior topics using the
/// configured <c>ILLMProvider</c> (TASK-PLAN-03, FR-PLAN-02).
/// </summary>
public interface ITopicGenerationService
{
    /// <summary>
    /// Generates and persists a new draft idea for a channel.
    /// </summary>
    /// <param name="channelId">The channel to generate an idea for.</param>
    /// <param name="actorUserId">The identifier of the user requesting generation; must own the channel.</param>
    /// <param name="nowUtc">The current UTC instant.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <exception cref="InvalidOperationException">The channel does not exist.</exception>
    /// <exception cref="UnauthorizedAccessException"><paramref name="actorUserId"/> does not own the channel.</exception>
    Task<TopicGenerationOutcome> GenerateTopicAsync(
        Guid channelId,
        string actorUserId,
        DateTimeOffset nowUtc,
        CancellationToken cancellationToken);
}
