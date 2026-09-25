using AutoCast.Providers.Common;

namespace AutoCast.Application.Workflow;

/// <summary>
/// Maps a failed provider call's <see cref="ProviderFailureCategory"/> to a retry decision for the
/// owning workflow-step attempt: exponential backoff with jitter for transient failures, the
/// provider's own <see cref="ProviderFailure.RetryAfter"/> hint (or a longer default) for rate
/// limiting, and no retry for failures that will not resolve themselves on a retry (EPIC-WF
/// TASK-WF-05; see docs/DEVELOPMENT.md "Workflow runtime" and GitHub issue #28, DISC-08).
/// </summary>
/// <remarks>
/// This class is a pure function of its inputs: it never sleeps, schedules, or mutates state, it
/// only computes a <see cref="WorkflowRetryDecision"/>. The caller (see
/// <see cref="WorkflowStepExecutor"/>) is responsible for acting on the decision, e.g. by
/// scheduling a delayed redispatch or marking the step terminally failed. A step that keeps
/// failing with a retryable category still becomes terminal once <see cref="MaxAttempts"/> attempts
/// have been made ("poison work"), so it does not retry forever. Jitter is applied through an
/// injectable delegate so tests can assert exact delay values without depending on non-deterministic
/// randomness or real clock time.
/// </remarks>
public sealed class WorkflowRetryPolicy
{
    /// <summary>The default maximum number of attempts (including the first) before a step becomes terminally failed.</summary>
    public const int DefaultMaxAttempts = 5;

    private static readonly TimeSpan DefaultBackoffBase = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan DefaultRateLimitBackoff = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan DefaultMaxBackoff = TimeSpan.FromMinutes(5);

    private readonly TimeSpan _backoffBase;
    private readonly TimeSpan _maxBackoff;
    private readonly TimeSpan _defaultRateLimitBackoff;
    private readonly Func<TimeSpan, TimeSpan> _jitter;

    /// <summary>
    /// Creates a <see cref="WorkflowRetryPolicy"/>.
    /// </summary>
    /// <param name="maxAttempts">
    /// The maximum number of attempts (including the first) before a transient or rate-limited
    /// failure stops being retried and becomes terminal; must be at least 1. Defaults to
    /// <see cref="DefaultMaxAttempts"/>.
    /// </param>
    /// <param name="backoffBase">
    /// The base delay for the first retry of a <see cref="ProviderFailureCategory.Transient"/>
    /// failure; doubles with each subsequent attempt. Defaults to 2 seconds.
    /// </param>
    /// <param name="maxBackoff">
    /// The upper bound applied to any computed backoff delay, including an honored
    /// <see cref="ProviderFailure.RetryAfter"/> hint. Defaults to 5 minutes.
    /// </param>
    /// <param name="defaultRateLimitBackoff">
    /// The delay used for a <see cref="ProviderFailureCategory.RateLimited"/> failure that does not
    /// carry a <see cref="ProviderFailure.RetryAfter"/> hint. Defaults to 30 seconds.
    /// </param>
    /// <param name="jitter">
    /// A function applied to a computed backoff delay before it is returned, used to avoid
    /// synchronized retries across many steps ("thundering herd"). Defaults to uniform +/-20%
    /// jitter. Tests can pass the identity function (<c>delay => delay</c>) for exact,
    /// deterministic delay assertions. Never applied to an honored <see cref="ProviderFailure.RetryAfter"/> hint.
    /// </param>
    public WorkflowRetryPolicy(
        int maxAttempts = DefaultMaxAttempts,
        TimeSpan? backoffBase = null,
        TimeSpan? maxBackoff = null,
        TimeSpan? defaultRateLimitBackoff = null,
        Func<TimeSpan, TimeSpan>? jitter = null)
    {
        if (maxAttempts < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(maxAttempts), maxAttempts, "At least one attempt must be permitted.");
        }

        MaxAttempts = maxAttempts;
        _backoffBase = ValidatePositive(backoffBase ?? DefaultBackoffBase, nameof(backoffBase));
        _maxBackoff = ValidatePositive(maxBackoff ?? DefaultMaxBackoff, nameof(maxBackoff));
        _defaultRateLimitBackoff = ValidatePositive(defaultRateLimitBackoff ?? DefaultRateLimitBackoff, nameof(defaultRateLimitBackoff));
        _jitter = jitter ?? ApplyDefaultJitter;
    }

    /// <summary>The configured maximum number of attempts before a retryable failure becomes terminal.</summary>
    public int MaxAttempts { get; }

    /// <summary>
    /// Evaluates the retry decision for a failed workflow-step attempt.
    /// </summary>
    /// <param name="failure">The classified provider failure that ended the attempt.</param>
    /// <param name="attemptNumber">The 1-based attempt number that just failed.</param>
    /// <returns>
    /// A <see cref="WorkflowRetryDecision"/> indicating whether to retry and, if so, the delay
    /// before the next attempt.
    /// </returns>
    public WorkflowRetryDecision Evaluate(ProviderFailure failure, int attemptNumber)
    {
        ArgumentNullException.ThrowIfNull(failure);
        if (attemptNumber < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(attemptNumber), attemptNumber, "The attempt number must be positive.");
        }

        if (attemptNumber >= MaxAttempts)
        {
            // Poison work: attempts are exhausted even though the failure category would
            // otherwise be retryable. The step must surface as terminally failed.
            return WorkflowRetryDecision.NoRetry();
        }

        return failure.Category switch
        {
            ProviderFailureCategory.Transient => WorkflowRetryDecision.Retry(ComputeTransientBackoff(attemptNumber)),
            ProviderFailureCategory.RateLimited => WorkflowRetryDecision.Retry(ComputeRateLimitedBackoff(failure)),
            ProviderFailureCategory.Validation => WorkflowRetryDecision.NoRetry(),
            ProviderFailureCategory.Configuration => WorkflowRetryDecision.NoRetry(),
            ProviderFailureCategory.Permanent => WorkflowRetryDecision.NoRetry(),
            _ => WorkflowRetryDecision.NoRetry()
        };
    }

    private TimeSpan ComputeTransientBackoff(int attemptNumber)
    {
        // attemptNumber is 1-based: the first retry (after attempt 1 fails) waits one base
        // interval, the second retry waits two intervals, and so on - doubling each time. The
        // exponent is capped before exponentiation so a very large configured MaxAttempts cannot
        // overflow the TimeSpan/double arithmetic below.
        var exponent = Math.Min(attemptNumber - 1, 30);
        var factor = Math.Pow(2, exponent);
        var rawTicks = _backoffBase.Ticks * factor;
        var boundedTicks = Math.Min(rawTicks, _maxBackoff.Ticks);
        return _jitter(TimeSpan.FromTicks((long)boundedTicks));
    }

    private TimeSpan ComputeRateLimitedBackoff(ProviderFailure failure)
    {
        if (failure.RetryAfter is { } retryAfter)
        {
            // The provider told us exactly how long to wait; honor it precisely (no jitter)
            // rather than second-guessing it, but still cap it for safety.
            return retryAfter > _maxBackoff ? _maxBackoff : retryAfter;
        }

        return _jitter(_defaultRateLimitBackoff);
    }

    private static TimeSpan ApplyDefaultJitter(TimeSpan delay)
    {
        var jitterFactor = 0.8 + (Random.Shared.NextDouble() * 0.4); // uniform in [0.8, 1.2)
        return TimeSpan.FromTicks((long)(delay.Ticks * jitterFactor));
    }

    private static TimeSpan ValidatePositive(TimeSpan value, string paramName)
    {
        if (value <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(paramName, value, "The duration must be positive.");
        }

        return value;
    }
}
