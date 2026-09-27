namespace AutoCast.Providers.Video;

/// <summary>
/// The resolved, non-vendor-specific configuration a <see cref="RunPodVideoGenerator"/> needs to
/// call a RunPod Serverless endpoint hosting Wan 2.2 (DISC-07, AGENTS.md). Deliberately a plain
/// settings object rather than an <c>IOptions&lt;T&gt;</c>-bound type: <c>AutoCast.Providers</c>
/// depends only on <c>AutoCast.Domain</c>, so configuration binding/validation happens in the
/// composition root (<c>AutoCast.Infrastructure</c>), which adapts its own options type into this one.
/// </summary>
/// <param name="EndpointId">The RunPod Serverless endpoint ID, or <see langword="null"/>/empty when not configured.</param>
/// <param name="ApiKey">The RunPod API key resolved from configuration/Key Vault, or <see langword="null"/>/empty when not configured. Never logged.</param>
public sealed record RunPodProviderSettings(string? EndpointId, string? ApiKey)
{
    /// <summary>
    /// Whether every setting required to actually call the RunPod endpoint is present. A missing
    /// setting means the adapter must fail closed with a
    /// <see cref="Common.ProviderFailureCategory.Configuration"/> outcome rather than attempt the call.
    /// </summary>
    public bool IsConfigured => !string.IsNullOrWhiteSpace(EndpointId) && !string.IsNullOrWhiteSpace(ApiKey);
}
