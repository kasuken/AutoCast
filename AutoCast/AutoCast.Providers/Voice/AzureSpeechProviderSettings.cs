namespace AutoCast.Providers.Voice;

/// <summary>
/// The resolved, non-vendor-specific configuration an <see cref="AzureSpeechVoiceProvider"/> needs
/// to call Azure AI Speech's text-to-speech REST endpoint (DISC-01). Deliberately a plain settings
/// object rather than an <c>IOptions&lt;T&gt;</c>-bound type: <c>AutoCast.Providers</c> depends only
/// on <c>AutoCast.Domain</c>, so configuration binding/validation happens in the composition root
/// (<c>AutoCast.Infrastructure</c>), which adapts its own options type into this one.
/// </summary>
/// <param name="Region">
/// The Azure AI Speech resource region (e.g. <c>eastus</c>), used to build the regional TTS
/// endpoint, or <see langword="null"/>/empty when not configured.
/// </param>
/// <param name="ApiKey">
/// The Azure AI Speech subscription key resolved from configuration/Key Vault, or
/// <see langword="null"/>/empty when not configured. Never logged.
/// </param>
public sealed record AzureSpeechProviderSettings(string? Region, string? ApiKey)
{
    /// <summary>
    /// Whether every setting required to actually call the text-to-speech endpoint is present. A
    /// missing setting means the adapter must fail closed with a
    /// <see cref="Common.ProviderFailureCategory.Configuration"/> outcome rather than attempt the call.
    /// </summary>
    public bool IsConfigured => !string.IsNullOrWhiteSpace(Region) && !string.IsNullOrWhiteSpace(ApiKey);
}
