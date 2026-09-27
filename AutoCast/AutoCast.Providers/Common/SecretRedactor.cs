using System.Text.RegularExpressions;

namespace AutoCast.Providers.Common;

/// <summary>
/// The single shared utility every provider adapter routes a failure/log message through before it
/// can carry secret- or token-shaped content (TASK-OBS-06; NFR-SEC-01/02). <see cref="ProviderFailure.Create"/>
/// already applies <see cref="Redact(string?)"/> to every message it is given, so every
/// <c>ProviderFailure</c> in the system gets this safety net "for free" regardless of which adapter
/// produced it.
/// </summary>
/// <remarks>
/// <para>
/// <b>Two complementary guarantees.</b> <see cref="RedactKnownSecrets"/> is the strong one: an
/// adapter that already knows the literal secret value it was configured with (its API key,
/// subscription key, or connection string - every adapter in this codebase does) can remove every
/// exact occurrence of that value, whatever shape it takes, before it has any chance to be echoed
/// back into a message by an upstream provider's response body. <see cref="Redact(string?)"/> is a
/// defense-in-depth pattern match for the common shapes a credential takes in HTTP diagnostics (an
/// <c>Authorization: Bearer</c> value, an Azure Storage/Service Bus connection string's key segment,
/// a SAS <c>sig=</c> query parameter, a JSON or key-value field named like an API key or secret) -
/// useful even when the specific value was never known to the caller ahead of time, or for text this
/// class did not anticipate.
/// </para>
/// <para>
/// Only the sensitive value is replaced with <see cref="RedactedPlaceholder"/>, never the whole
/// message, so the rest of a diagnostic message stays useful for operators.
/// </para>
/// </remarks>
public static class SecretRedactor
{
    /// <summary>The fixed placeholder substituted for any redacted secret value.</summary>
    public const string RedactedPlaceholder = "[REDACTED]";

    private static readonly Regex ConnectionStringKeyPattern = new(
        @"\b(AccountKey|SharedAccessKey|SharedAccessSignature)\s*=\s*[^;""'\s]+",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex BearerTokenPattern = new(
        @"\bBearer\s+[A-Za-z0-9\-_.~+/]+=*",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex KeyValueSecretPattern = new(
        @"\b(api[-_]?key|subscription[-_]?key|client[-_]?secret|access[-_]?token|password)\s*[:=]\s*[^;&""'\s]+",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex JsonSecretFieldPattern = new(
        @"""(api[-_]?key|subscription[-_]?key|client[-_]?secret|access[-_]?token|password|connectionstring)""\s*:\s*""[^""]*""",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex SasSignaturePattern = new(
        @"([?&]sig=)[^&""'\s]+",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    /// <summary>
    /// Replaces every occurrence of a well-known credential shape (connection-string key segment,
    /// bearer token, API-key-style key/value or JSON field, SAS signature) in <paramref name="text"/>
    /// with <see cref="RedactedPlaceholder"/>. Always safe to call on text whose origin is not fully
    /// trusted (an upstream provider's response body, an exception's message); text with no such
    /// shape is returned unchanged.
    /// </summary>
    public static string Redact(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return text ?? string.Empty;
        }

        var redacted = ConnectionStringKeyPattern.Replace(text, m => $"{m.Groups[1].Value}={RedactedPlaceholder}");
        redacted = BearerTokenPattern.Replace(redacted, _ => $"Bearer {RedactedPlaceholder}");
        redacted = KeyValueSecretPattern.Replace(redacted, m => $"{m.Groups[1].Value}={RedactedPlaceholder}");
        redacted = JsonSecretFieldPattern.Replace(redacted, m => $"\"{m.Groups[1].Value}\":\"{RedactedPlaceholder}\"");
        redacted = SasSignaturePattern.Replace(redacted, m => $"{m.Groups[1].Value}{RedactedPlaceholder}");
        return redacted;
    }

    /// <summary>
    /// Replaces every exact, case-sensitive occurrence of any non-blank value in
    /// <paramref name="knownSecrets"/> (e.g. the API key or connection string a provider adapter was
    /// configured with) within <paramref name="text"/> with <see cref="RedactedPlaceholder"/>, then
    /// applies <see cref="Redact(string?)"/> for defense in depth. Adapters call this when building a
    /// failure message from content they do not fully control (an HTTP response body excerpt, a
    /// provider-reported error string) so the literal secret they were configured with can never
    /// survive into that message, even if the upstream response echoes it back in a shape
    /// <see cref="Redact(string?)"/> alone would not recognize.
    /// </summary>
    /// <param name="text">The text to redact; <see langword="null"/> is treated as empty.</param>
    /// <param name="knownSecrets">
    /// The literal secret values already known to the caller (e.g. <c>settings.ApiKey</c>). Blank
    /// entries are ignored.
    /// </param>
    public static string RedactKnownSecrets(string? text, params string?[] knownSecrets)
    {
        var redacted = text ?? string.Empty;
        foreach (var secret in knownSecrets)
        {
            if (!string.IsNullOrWhiteSpace(secret) && redacted.Contains(secret, StringComparison.Ordinal))
            {
                redacted = redacted.Replace(secret, RedactedPlaceholder, StringComparison.Ordinal);
            }
        }

        return Redact(redacted);
    }
}
