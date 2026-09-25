namespace AutoCast.Application.Workflow;

/// <summary>
/// The outcome of evaluating <see cref="WorkflowRetryPolicy"/> against a failed workflow-step
/// attempt: whether another attempt should be scheduled and, if so, after how long.
/// </summary>
public sealed record WorkflowRetryDecision
{
    private WorkflowRetryDecision(bool shouldRetry, TimeSpan delay)
    {
        ShouldRetry = shouldRetry;
        Delay = delay;
    }

    /// <summary>Whether the failed attempt should be retried.</summary>
    public bool ShouldRetry { get; }

    /// <summary>
    /// The delay to wait before the next attempt is dispatched. Always <see cref="TimeSpan.Zero"/>
    /// when <see cref="ShouldRetry"/> is <see langword="false"/>.
    /// </summary>
    public TimeSpan Delay { get; }

    /// <summary>Creates a decision indicating a retry should be scheduled after <paramref name="delay"/>.</summary>
    /// <param name="delay">A non-negative delay before the next attempt.</param>
    public static WorkflowRetryDecision Retry(TimeSpan delay)
    {
        if (delay < TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(delay), delay, "The retry delay cannot be negative.");
        }

        return new WorkflowRetryDecision(shouldRetry: true, delay);
    }

    /// <summary>Creates a decision indicating the attempt is terminally failed and must not be retried.</summary>
    public static WorkflowRetryDecision NoRetry() => new(shouldRetry: false, TimeSpan.Zero);
}
