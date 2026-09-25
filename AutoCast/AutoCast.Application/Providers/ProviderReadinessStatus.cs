namespace AutoCast.Application.Providers;

/// <summary>
/// The readiness status of a single configured provider, used to gate automation startup.
/// </summary>
public enum ProviderReadinessStatus
{
    /// <summary>The provider is fully configured and reachable.</summary>
    Ready = 1,

    /// <summary>The provider is missing required configuration (e.g. an unresolvable secret reference).</summary>
    MissingConfiguration,

    /// <summary>The provider rejected the credential used to authenticate.</summary>
    AuthorizationFailed,

    /// <summary>The provider rejected the call due to rate limiting or quota exhaustion.</summary>
    QuotaExceeded,

    /// <summary>The provider could not be reached, timed out, or its readiness could not be determined.</summary>
    Unavailable
}
