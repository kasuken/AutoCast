namespace AutoCast.Providers.Common;

/// <summary>
/// Per-call options for a provider invocation, satisfying the platform requirement that every
/// provider call have an explicit timeout (FR-PROVIDER-03).
/// </summary>
public sealed record ProviderCallOptions
{
    private ProviderCallOptions(TimeSpan timeout, Guid correlationId)
    {
        Timeout = timeout;
        CorrelationId = correlationId;
    }

    /// <summary>The maximum time to wait for the call to complete before it is treated as timed out.</summary>
    public TimeSpan Timeout { get; }

    /// <summary>The correlation identifier used to trace this call across logs and failures.</summary>
    public Guid CorrelationId { get; }

    /// <summary>
    /// Creates validated <see cref="ProviderCallOptions"/>.
    /// </summary>
    /// <param name="timeout">The call timeout; must be greater than <see cref="TimeSpan.Zero"/>.</param>
    /// <param name="correlationId">An optional correlation identifier; a new one is generated when omitted.</param>
    /// <returns>A new <see cref="ProviderCallOptions"/> instance.</returns>
    public static ProviderCallOptions Create(TimeSpan timeout, Guid? correlationId = null)
    {
        if (timeout <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(timeout), timeout, "The timeout must be greater than zero.");
        }

        return new ProviderCallOptions(timeout, correlationId ?? Guid.NewGuid());
    }
}
