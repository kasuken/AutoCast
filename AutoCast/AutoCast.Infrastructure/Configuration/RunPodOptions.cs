namespace AutoCast.Infrastructure.Configuration;

/// <summary>
/// Configuration for the RunPod Serverless endpoint hosting Wan 2.2, used by
/// <c>RunPodVideoGenerator</c> (DISC-07). Every setting is optional at the options-binding level: a
/// missing endpoint ID or API key does not fail application startup, since local development and CI
/// must still be able to run without a configured RunPod endpoint. Instead, the adapter itself fails
/// closed per call with a <c>ProviderFailureCategory.Configuration</c> outcome (see
/// <c>RunPodProviderSettings.IsConfigured</c>).
/// </summary>
public sealed class RunPodOptions
{
    /// <summary>The configuration section this binds from.</summary>
    public const string SectionName = "Providers:RunPod";

    /// <summary>The RunPod Serverless endpoint ID.</summary>
    public string? EndpointId { get; set; }

    /// <summary>
    /// The RunPod API key. Resolved through Azure Key Vault-backed configuration in non-local
    /// environments (AGENTS.md, DISC-07); never logged.
    /// </summary>
    public string? ApiKey { get; set; }
}
