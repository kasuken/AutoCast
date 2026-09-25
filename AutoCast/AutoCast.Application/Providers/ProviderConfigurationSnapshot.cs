using AutoCast.Domain.Enums;

namespace AutoCast.Application.Providers;

/// <summary>
/// A read-only, serialization-safe projection of a provider configuration.
/// </summary>
/// <remarks>
/// This snapshot never contains a resolved secret value: <see cref="SecretReferenceKeyVaultNames"/>
/// maps each configured secret key to the Key Vault secret <em>name</em> only, never to the value
/// stored under that name. This makes it safe to serialize, log, or return from an API.
/// </remarks>
public sealed record ProviderConfigurationSnapshot
{
    /// <summary>The identifier of the provider configuration.</summary>
    public required Guid Id { get; init; }

    /// <summary>The kind of provider this configuration selects (e.g. LLM, voice, image).</summary>
    public required ProviderKind Kind { get; init; }

    /// <summary>The selected provider's name (e.g. adapter identifier).</summary>
    public required string ProviderName { get; init; }

    /// <summary>Whether this provider configuration is currently enabled for use.</summary>
    public required bool IsEnabled { get; init; }

    /// <summary>The configured non-secret settings, keyed by setting name.</summary>
    public required IReadOnlyDictionary<string, string> NonSecretSettings { get; init; }

    /// <summary>
    /// The configured Key Vault secret references, keyed by setting name, mapping to the Key Vault
    /// secret <em>name</em> (never the resolved secret value).
    /// </summary>
    public required IReadOnlyDictionary<string, string> SecretReferenceKeyVaultNames { get; init; }

    /// <summary>The UTC timestamp at which this configuration was last updated.</summary>
    public required DateTimeOffset UpdatedAtUtc { get; init; }
}
