using AutoCast.Providers.Common;

namespace AutoCast.Providers.Voice;

/// <summary>
/// The inputs required to synthesize narration audio from script text.
/// </summary>
public sealed record NarrationRequest
{
    /// <summary>The narration text to synthesize.</summary>
    public required string ScriptText { get; init; }

    /// <summary>The provider-specific identifier of the voice to use.</summary>
    public required string VoiceId { get; init; }

    /// <summary>An optional speaking rate multiplier (e.g. 1.0 is normal speed), when supported by the provider.</summary>
    public double? SpeakingRate { get; init; }
}

/// <summary>
/// The synthesized narration audio produced by a voice provider.
/// </summary>
public sealed record NarrationResult
{
    /// <summary>The raw encoded audio bytes.</summary>
    public required byte[] AudioContent { get; init; }

    /// <summary>The MIME content type of <see cref="AudioContent"/> (e.g. "audio/mpeg").</summary>
    public required string ContentType { get; init; }

    /// <summary>The duration of the synthesized audio.</summary>
    public required TimeSpan Duration { get; init; }

    /// <summary>The voice identifier that was actually used to synthesize the audio.</summary>
    public required string VoiceId { get; init; }
}

/// <summary>
/// A vendor-neutral contract for text-to-speech narration generation. Implementations adapt a
/// specific voice/TTS vendor.
/// </summary>
public interface IVoiceProvider
{
    /// <summary>
    /// Synthesizes narration audio for the given script text.
    /// </summary>
    /// <param name="request">The script text and voice selection.</param>
    /// <param name="options">The call timeout and correlation identifier.</param>
    /// <param name="cancellationToken">A token to cancel the call.</param>
    /// <returns>An outcome containing the synthesized <see cref="NarrationResult"/>, or a failure.</returns>
    Task<ProviderOutcome<NarrationResult>> GenerateNarrationAsync(
        NarrationRequest request,
        ProviderCallOptions options,
        CancellationToken cancellationToken);
}
