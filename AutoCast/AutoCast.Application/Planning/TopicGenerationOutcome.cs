namespace AutoCast.Application.Planning;

/// <summary>
/// The outcome of a topic-generation attempt. Modeled as a result rather than an exception so that
/// expected provider-failure states (timeout, missing configuration, invalid provider output) are
/// ordinary data the UI can render as an empty/error state without a try/catch (TASK-PLAN-03,
/// TASK-PLAN-04).
/// </summary>
public sealed record TopicGenerationOutcome
{
    /// <summary>Whether a new, persisted idea was produced.</summary>
    public required bool Success { get; init; }

    /// <summary>The newly created idea; <see langword="null"/> unless <see cref="Success"/> is <see langword="true"/>.</summary>
    public ContentIdeaSnapshot? Idea { get; init; }

    /// <summary>A human-readable, secret-free failure description; <see langword="null"/> unless <see cref="Success"/> is <see langword="false"/>.</summary>
    public string? FailureMessage { get; init; }

    /// <summary>Whether the same request could reasonably be retried.</summary>
    public bool IsRetryable { get; init; }

    public static TopicGenerationOutcome Succeeded(ContentIdeaSnapshot idea) =>
        new() { Success = true, Idea = idea };

    public static TopicGenerationOutcome Failed(string failureMessage, bool isRetryable) =>
        new() { Success = false, FailureMessage = failureMessage, IsRetryable = isRetryable };
}
