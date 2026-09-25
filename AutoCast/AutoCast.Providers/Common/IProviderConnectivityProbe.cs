using AutoCast.Domain.Enums;

namespace AutoCast.Providers.Common;

/// <summary>
/// An optional, per-provider-kind connectivity check used to gate automation startup on provider
/// readiness, independent of the domain-facing provider contracts (e.g. <c>ILLMProvider</c>).
/// </summary>
/// <remarks>
/// A probe implementation reports success as <c>ProviderOutcome&lt;bool&gt;.Success(true)</c>, or a
/// <see cref="ProviderFailure"/> with the category that best matches the underlying cause:
/// <see cref="ProviderFailureCategory.Configuration"/> for missing/invalid configuration,
/// <see cref="ProviderFailureCategory.Permanent"/> for a rejected/invalid credential,
/// <see cref="ProviderFailureCategory.RateLimited"/> for a quota/rate-limit rejection, and
/// <see cref="ProviderFailureCategory.Transient"/> for a timeout or other transient unavailability.
/// Real vendor-specific probes are implemented in a later epic; this contract only defines the
/// shape adapters must satisfy.
/// </remarks>
public interface IProviderConnectivityProbe
{
    /// <summary>The provider kind this probe checks connectivity for.</summary>
    ProviderKind Kind { get; }

    /// <summary>
    /// Performs a lightweight connectivity/authorization check against the underlying provider.
    /// </summary>
    /// <param name="options">The call timeout and correlation identifier.</param>
    /// <param name="cancellationToken">A token to cancel the call.</param>
    /// <returns>
    /// A successful outcome of <see langword="true"/> when the provider is reachable and
    /// authorized, or a failure describing why it is not.
    /// </returns>
    Task<ProviderOutcome<bool>> CheckAsync(ProviderCallOptions options, CancellationToken cancellationToken);
}
