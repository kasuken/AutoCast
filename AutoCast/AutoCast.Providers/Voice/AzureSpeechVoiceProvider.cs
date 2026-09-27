using System.Net;
using System.Net.Http.Headers;
using System.Text;
using AutoCast.Providers.Common;

namespace AutoCast.Providers.Voice;

/// <summary>
/// The first <see cref="IVoiceProvider"/> implementation (TASK-MEDIA-01, DISC-01): Azure AI Speech
/// (Cognitive Services Speech) neural text-to-speech over its REST synthesis endpoint, using SSML so
/// pacing (<see cref="NarrationRequest.SpeakingRate"/>) can be controlled without a second call.
/// </summary>
/// <remarks>
/// <para>
/// <b>Endpoint and format.</b> Calls <c>POST https://{region}.tts.speech.microsoft.com/cognitiveservices/v1</c>
/// with header <c>Ocp-Apim-Subscription-Key</c> (never logged) and
/// <c>X-Microsoft-OutputFormat: audio-16khz-128kbitrate-mono-mp3</c>, so the response body is raw
/// MP3 audio at a known, fixed bitrate.
/// </para>
/// <para>
/// <b>Duration.</b> The REST synthesis endpoint returns only audio bytes, no duration metadata (unlike
/// the Speech SDK's synthesis result). Because the output format is pinned to a constant 128 kbit/s
/// bitrate, <see cref="NarrationResult.Duration"/> is estimated from the encoded byte count
/// (<c>bytes * 8 / 128000</c>) rather than measured by decoding the MP3 - an accepted approximation
/// for MVP that ignores the few bytes of container/frame overhead.
/// </para>
/// </remarks>
public sealed class AzureSpeechVoiceProvider : IVoiceProvider
{
    /// <summary>The provider name recorded on every <see cref="ProviderFailure"/> and used for telemetry.</summary>
    public const string ProviderName = "AzureSpeechVoiceProvider";

    private const string OutputFormat = "audio-16khz-128kbitrate-mono-mp3";
    private const long BitsPerSecond = 128_000;

    private readonly HttpClient _httpClient;
    private readonly AzureSpeechProviderSettings _settings;

    /// <summary>Creates an <see cref="AzureSpeechVoiceProvider"/>.</summary>
    /// <param name="httpClient">The HTTP client used to call Azure AI Speech, with its base address already set to the region-specific TTS host.</param>
    /// <param name="settings">The resolved Azure AI Speech region/API key configuration.</param>
    public AzureSpeechVoiceProvider(HttpClient httpClient, AzureSpeechProviderSettings settings)
    {
        ArgumentNullException.ThrowIfNull(httpClient);
        ArgumentNullException.ThrowIfNull(settings);
        _httpClient = httpClient;
        _settings = settings;
    }

    /// <inheritdoc />
    public async Task<ProviderOutcome<NarrationResult>> GenerateNarrationAsync(
        NarrationRequest request,
        ProviderCallOptions options,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(options);

        if (!_settings.IsConfigured)
        {
            return ProviderOutcome<NarrationResult>.Failed(ProviderFailure.Create(
                ProviderFailureCategory.Configuration,
                ProviderName,
                "Azure AI Speech is not configured (Providers:AzureSpeech:Region/ApiKey). See DISC-01.",
                options.CorrelationId,
                DateTimeOffset.UtcNow));
        }

        try
        {
            return await ProviderCallExecutor.ExecuteAsync(
                ProviderName,
                options,
                token => SynthesizeAsync(request, token),
                cancellationToken).ConfigureAwait(false);
        }
        catch (AzureSpeechHttpException exception)
        {
            return ProviderOutcome<NarrationResult>.Failed(ProviderFailure.Create(
                exception.Category,
                ProviderName,
                exception.Message,
                options.CorrelationId,
                DateTimeOffset.UtcNow,
                exception.RetryAfter));
        }
    }

    private async Task<NarrationResult> SynthesizeAsync(NarrationRequest request, CancellationToken cancellationToken)
    {
        var ssml = BuildSsml(request);

        using var httpRequest = new HttpRequestMessage(HttpMethod.Post, "cognitiveservices/v1");
        httpRequest.Headers.TryAddWithoutValidation("Ocp-Apim-Subscription-Key", _settings.ApiKey);
        httpRequest.Headers.TryAddWithoutValidation("X-Microsoft-OutputFormat", OutputFormat);
        httpRequest.Headers.UserAgent.Add(new ProductInfoHeaderValue("AutoCast", "1.0"));
        httpRequest.Content = new StringContent(ssml, Encoding.UTF8, "application/ssml+xml");

        using var response = await _httpClient.SendAsync(httpRequest, cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            throw await BuildHttpExceptionAsync(response, _settings.ApiKey, cancellationToken).ConfigureAwait(false);
        }

        var audioContent = await response.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false);
        if (audioContent.Length == 0)
        {
            throw new AzureSpeechHttpException(
                ProviderFailureCategory.Validation, "Azure AI Speech returned an empty audio payload.", null);
        }

        var estimatedSeconds = audioContent.Length * 8.0 / BitsPerSecond;
        return new NarrationResult
        {
            AudioContent = audioContent,
            ContentType = "audio/mpeg",
            Duration = TimeSpan.FromSeconds(estimatedSeconds),
            VoiceId = request.VoiceId
        };
    }

    private static string BuildSsml(NarrationRequest request)
    {
        var rate = request.SpeakingRate is { } speakingRate
            ? FormattableString.Invariant($"{Math.Round((speakingRate - 1) * 100, MidpointRounding.AwayFromZero):+0;-0;0}%")
            : "0%";

        return "<speak version=\"1.0\" xmlns=\"http://www.w3.org/2001/10/synthesis\" xml:lang=\"en-US\">" +
               $"<voice name=\"{EscapeXml(request.VoiceId)}\">" +
               $"<prosody rate=\"{rate}\">{EscapeXml(request.ScriptText)}</prosody>" +
               "</voice></speak>";
    }

    private static string EscapeXml(string value) =>
        value
            .Replace("&", "&amp;", StringComparison.Ordinal)
            .Replace("<", "&lt;", StringComparison.Ordinal)
            .Replace(">", "&gt;", StringComparison.Ordinal)
            .Replace("\"", "&quot;", StringComparison.Ordinal)
            .Replace("'", "&apos;", StringComparison.Ordinal);

    private static async Task<AzureSpeechHttpException> BuildHttpExceptionAsync(
        HttpResponseMessage response, string? apiKey, CancellationToken cancellationToken)
    {
        var statusCode = (int)response.StatusCode;

        if (response.StatusCode == HttpStatusCode.TooManyRequests)
        {
            return new AzureSpeechHttpException(
                ProviderFailureCategory.RateLimited,
                $"Azure AI Speech rejected the call with HTTP {statusCode} (rate limited).",
                response.Headers.RetryAfter is { } retryAfter ? ResolveRetryAfter(retryAfter) : null);
        }

        if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
        {
            return new AzureSpeechHttpException(
                ProviderFailureCategory.Permanent,
                $"Azure AI Speech rejected the call with HTTP {statusCode} (authorization failed).",
                null);
        }

        if (statusCode >= 500)
        {
            return new AzureSpeechHttpException(
                ProviderFailureCategory.Transient,
                $"Azure AI Speech returned a transient HTTP {statusCode} error.",
                null);
        }

        // A size-bounded excerpt only: never the full response body, and never any request header
        // (which would carry the subscription key). The configured subscription key is also redacted
        // from the excerpt itself, on top of the generic SecretRedactor patterns
        // ProviderFailure.Create applies, in case an upstream error message quotes it (TASK-OBS-06).
        var body = await SafeReadBodyAsync(response, cancellationToken).ConfigureAwait(false);
        var excerpt = body.Length > 256 ? body[..256] : body;
        var redactedExcerpt = SecretRedactor.RedactKnownSecrets(excerpt, apiKey);
        return new AzureSpeechHttpException(
            ProviderFailureCategory.Validation,
            $"Azure AI Speech rejected the call with HTTP {statusCode}: {redactedExcerpt}",
            null);
    }

    private static async Task<string> SafeReadBodyAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        try
        {
            return await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception)
        {
            return string.Empty;
        }
    }

    private static TimeSpan? ResolveRetryAfter(RetryConditionHeaderValue retryAfter) =>
        retryAfter.Delta ?? (retryAfter.Date is { } date ? date - DateTimeOffset.UtcNow : null);
}

/// <summary>An HTTP-level failure calling Azure AI Speech, categorized for <see cref="ProviderFailure"/>.</summary>
internal sealed class AzureSpeechHttpException(ProviderFailureCategory category, string message, TimeSpan? retryAfter)
    : Exception(message)
{
    public ProviderFailureCategory Category { get; } = category;
    public TimeSpan? RetryAfter { get; } = retryAfter;
}
