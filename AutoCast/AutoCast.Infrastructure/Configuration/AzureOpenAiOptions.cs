using AutoCast.Providers.Llm;

namespace AutoCast.Infrastructure.Configuration;

/// <summary>
/// Configuration for the Azure OpenAI deployment used by <c>AzureOpenAiLlmProvider</c> and
/// <c>AzureOpenAiResearchProvider</c> (DISC-01). Every setting is optional at the options-binding
/// level: a missing endpoint, API key, or chat deployment does not fail application startup, since
/// local development and CI must still be able to run without a configured Azure OpenAI resource.
/// Instead, the adapters themselves fail closed per call with a
/// <c>ProviderFailureCategory.Configuration</c> outcome (see <c>AzureOpenAiProviderSettings.IsConfigured</c>).
/// </summary>
public sealed class AzureOpenAiOptions
{
    /// <summary>The configuration section this binds from.</summary>
    public const string SectionName = "Providers:AzureOpenAI";

    /// <summary>The Azure OpenAI resource endpoint (e.g. "https://my-resource.openai.azure.com").</summary>
    public string? Endpoint { get; set; }

    /// <summary>
    /// The Azure OpenAI API key. Resolved through Azure Key Vault-backed configuration in non-local
    /// environments (AGENTS.md, DISC-01); never logged.
    /// </summary>
    public string? ApiKey { get; set; }

    /// <summary>The name of the chat-completions deployment used for topic, script, and review generation.</summary>
    public string? ChatDeployment { get; set; }

    /// <summary>The name of the image-generation deployment used for thumbnails/images (a later media epic).</summary>
    public string? ImageDeployment { get; set; }

    /// <summary>The Azure OpenAI REST API version to call.</summary>
    public string ApiVersion { get; set; } = AzureOpenAiProviderSettings.DefaultApiVersion;
}
