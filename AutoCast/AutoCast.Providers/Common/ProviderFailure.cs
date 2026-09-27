using AutoCast.Domain.Common;

namespace AutoCast.Providers.Common;

/// <summary>
/// Classifies why a provider call did not produce a value, and whether retrying the same call
/// could plausibly succeed.
/// </summary>
public enum ProviderFailureCategory
{
    /// <summary>A transient infrastructure issue (e.g. timeout, network blip) that may succeed on retry.</summary>
    Transient = 1,

    /// <summary>The provider rejected the call due to rate limiting; retrying later may succeed.</summary>
    RateLimited,

    /// <summary>The provider returned a response that failed structural/business validation; retrying the same input will not help.</summary>
    Validation,

    /// <summary>The provider adapter or credentials are misconfigured; retrying will not help until configuration is fixed.</summary>
    Configuration,

    /// <summary>The provider call failed in a way that is not expected to succeed on retry.</summary>
    Permanent
}

/// <summary>
/// Describes a failed provider call in a vendor-neutral shape suitable for logging, retry policies,
/// and workflow error reporting.
/// </summary>
/// <remarks>
/// <see cref="Message"/> must never contain secret-bearing content (API keys, tokens, connection
/// strings, raw request/response payloads). Provider adapters are responsible for redacting such
/// content before constructing a <see cref="ProviderFailure"/>.
/// </remarks>
public sealed record ProviderFailure
{
    private ProviderFailure(
        ProviderFailureCategory category,
        string providerName,
        string message,
        Guid correlationId,
        DateTimeOffset occurredAtUtc,
        TimeSpan? retryAfter)
    {
        Category = category;
        ProviderName = providerName;
        Message = message;
        CorrelationId = correlationId;
        OccurredAtUtc = occurredAtUtc;
        RetryAfter = retryAfter;
    }

    /// <summary>The category of failure, used to decide retry behavior.</summary>
    public ProviderFailureCategory Category { get; }

    /// <summary>The name of the provider that produced the failure (e.g. adapter identifier), never a vendor SDK type.</summary>
    public string ProviderName { get; }

    /// <summary>A human-readable, secret-free description of what went wrong.</summary>
    public string Message { get; }

    /// <summary>The correlation identifier of the call that failed, for tracing across logs.</summary>
    public Guid CorrelationId { get; }

    /// <summary>The UTC timestamp at which the failure was observed.</summary>
    public DateTimeOffset OccurredAtUtc { get; }

    /// <summary>
    /// The provider-suggested delay before retrying, when known. Only meaningful when
    /// <see cref="Category"/> is <see cref="ProviderFailureCategory.RateLimited"/> or
    /// <see cref="ProviderFailureCategory.Transient"/>.
    /// </summary>
    public TimeSpan? RetryAfter { get; }

    /// <summary>Whether a caller could reasonably retry the same call, computed from <see cref="Category"/>.</summary>
    public bool IsRetryable => Category is ProviderFailureCategory.Transient or ProviderFailureCategory.RateLimited;

    /// <summary>
    /// Creates a validated <see cref="ProviderFailure"/>.
    /// </summary>
    /// <param name="category">The failure category.</param>
    /// <param name="providerName">The provider name; required, non-blank, max 128 characters.</param>
    /// <param name="message">A secret-free failure description; required, non-blank, max 4096 characters.</param>
    /// <param name="correlationId">The correlation identifier of the failed call.</param>
    /// <param name="occurredAtUtc">The UTC timestamp of the failure; must use a zero UTC offset.</param>
    /// <param name="retryAfter">An optional non-negative suggested retry delay.</param>
    /// <returns>A new <see cref="ProviderFailure"/> instance.</returns>
    public static ProviderFailure Create(
        ProviderFailureCategory category,
        string providerName,
        string message,
        Guid correlationId,
        DateTimeOffset occurredAtUtc,
        TimeSpan? retryAfter = null)
    {
        if (!Enum.IsDefined(category))
        {
            throw new ArgumentOutOfRangeException(nameof(category), category, "The failure category is not supported.");
        }

        if (retryAfter is { } retryAfterValue && retryAfterValue < TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(retryAfter), retryAfterValue, "The retry-after duration cannot be negative.");
        }

        return new ProviderFailure(
            category,
            DomainGuard.RequiredText(providerName, nameof(providerName), 128),
            // Every ProviderFailure message is routed through the shared SecretRedactor here - the
            // single choke point every adapter's ProviderFailure.Create call passes through - so a
            // credential- or token-shaped substring an adapter failed to strip out itself (e.g. one
            // echoed back into an upstream error response body) still cannot reach this failure's
            // Message, and therefore cannot reach logs, trace attributes, or persisted
            // WorkflowStep/WorkflowExecution failure reasons downstream (TASK-OBS-06, NFR-SEC-01/02).
            DomainGuard.RequiredText(SecretRedactor.Redact(message), nameof(message), 4096),
            correlationId,
            DomainGuard.Utc(occurredAtUtc, nameof(occurredAtUtc)),
            retryAfter);
    }
}
