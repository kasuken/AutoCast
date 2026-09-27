namespace AutoCast.Providers.Llm;

/// <summary>
/// The resolved, non-vendor-specific configuration an <see cref="AzureOpenAiLlmProvider"/> needs to
/// call an Azure OpenAI chat completions deployment (DISC-01). Deliberately a plain settings object
/// rather than an <c>IOptions&lt;T&gt;</c>-bound type: <c>AutoCast.Providers</c> depends only on
/// <c>AutoCast.Domain</c>, so configuration binding/validation happens in the composition root
/// (<c>AutoCast.Infrastructure</c>), which adapts its own options type into this one.
/// </summary>
/// <param name="Endpoint">
/// The Azure OpenAI resource endpoint (e.g. <c>https://my-resource.openai.azure.com</c>), or
/// <see langword="null"/>/empty when not configured.
/// </param>
/// <param name="ApiKey">
/// The Azure OpenAI API key resolved from configuration/Key Vault, or <see langword="null"/>/empty
/// when not configured. Never logged.
/// </param>
/// <param name="ChatDeployment">
/// The name of the chat-completions deployment to call, or <see langword="null"/>/empty when not
/// configured.
/// </param>
/// <param name="ApiVersion">The Azure OpenAI REST API version to call.</param>
/// <param name="ImageDeployment">
/// The name of the DALL-E 3 image-generation deployment to call (TASK-META-01, DISC-01), or
/// <see langword="null"/>/empty when not configured.
/// </param>
public sealed record AzureOpenAiProviderSettings(
    string? Endpoint,
    string? ApiKey,
    string? ChatDeployment,
    string ApiVersion = AzureOpenAiProviderSettings.DefaultApiVersion,
    string? ImageDeployment = null)
{
    /// <summary>The Azure OpenAI chat-completions API version used when none is configured.</summary>
    public const string DefaultApiVersion = "2024-10-21";

    /// <summary>
    /// Whether every setting required to actually call the chat-completions endpoint is present.
    /// A missing setting means the adapter must fail closed with a
    /// <see cref="Common.ProviderFailureCategory.Configuration"/> outcome rather than attempt the call.
    /// </summary>
    public bool IsConfigured =>
        !string.IsNullOrWhiteSpace(Endpoint) &&
        !string.IsNullOrWhiteSpace(ApiKey) &&
        !string.IsNullOrWhiteSpace(ChatDeployment);

    /// <summary>
    /// Whether every setting required to call the DALL-E 3 image-generation endpoint is present
    /// (TASK-META-01). A missing setting means <c>AzureOpenAiThumbnailProvider</c> must fail closed
    /// with a <see cref="Common.ProviderFailureCategory.Configuration"/> outcome rather than attempt
    /// the call.
    /// </summary>
    public bool IsImageConfigured =>
        !string.IsNullOrWhiteSpace(Endpoint) &&
        !string.IsNullOrWhiteSpace(ApiKey) &&
        !string.IsNullOrWhiteSpace(ImageDeployment);
}
