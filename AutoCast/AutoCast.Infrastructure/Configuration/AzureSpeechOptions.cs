namespace AutoCast.Infrastructure.Configuration;

/// <summary>
/// Configuration for the Azure AI Speech resource used by <c>AzureSpeechVoiceProvider</c> (DISC-01).
/// Every setting is optional at the options-binding level: a missing region or API key does not
/// fail application startup, since local development and CI must still be able to run without a
/// configured Azure AI Speech resource. Instead, the adapter itself fails closed per call with a
/// <c>ProviderFailureCategory.Configuration</c> outcome (see <c>AzureSpeechProviderSettings.IsConfigured</c>).
/// </summary>
public sealed class AzureSpeechOptions
{
    /// <summary>The configuration section this binds from.</summary>
    public const string SectionName = "Providers:AzureSpeech";

    /// <summary>The Azure AI Speech resource region (e.g. "eastus"), used to build the regional TTS endpoint.</summary>
    public string? Region { get; set; }

    /// <summary>
    /// The Azure AI Speech subscription key. Resolved through Azure Key Vault-backed configuration
    /// in non-local environments (AGENTS.md, DISC-01); never logged.
    /// </summary>
    public string? ApiKey { get; set; }
}
