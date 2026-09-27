using System.Text.Json;
using System.Text.Json.Serialization;
using AutoCast.Providers.Common;
using AutoCast.Providers.Storage;

namespace AutoCast.Providers.Assembly;

/// <summary>
/// The <see cref="IVideoValidationProvider"/> implementation backing TASK-MEDIA-09: downloads the
/// assembled candidate video via <see cref="IAssetStorage"/> and inspects it with <c>ffprobe</c>
/// (DISC-05's ffmpeg toolchain) to report its actual duration, audio presence, codec, and
/// resolution.
/// </summary>
/// <remarks>
/// A video <c>ffprobe</c> cannot decode at all (corrupt or truncated content) is a validation
/// <em>finding</em> (<see cref="VideoValidationResult.IsValid"/> <see langword="false"/> with a
/// descriptive <see cref="VideoValidationResult.Findings"/> entry), not a
/// <see cref="ProviderFailure"/> - the file was successfully retrieved and inspected, it simply
/// failed inspection. A genuine infrastructure problem (the asset could not be downloaded, or
/// <c>ffprobe</c> itself timed out) is reported as a <see cref="ProviderFailure"/> instead. This
/// provider does not itself judge DISC-02's duration/scene-count tolerances against
/// <see cref="VideoValidationRequest.ExpectedDurationSeconds"/>/<see cref="VideoValidationRequest.ExpectedSceneCount"/>
/// - it reports facts; <c>ValidateVideoJob</c> applies those thresholds.
/// </remarks>
public sealed class FfprobeVideoValidationProvider : IVideoValidationProvider
{
    /// <summary>The provider name recorded on every <see cref="ProviderFailure"/> and used for telemetry.</summary>
    public const string ProviderName = "FfprobeVideoValidationProvider";

    private const int StderrTailLength = 2000;

    private readonly IAssetStorage _assetStorage;
    private readonly IProcessRunner _processRunner;
    private readonly FfprobeProviderSettings _settings;

    /// <summary>Creates an <see cref="FfprobeVideoValidationProvider"/>.</summary>
    /// <param name="assetStorage">The storage layer the assembled video is downloaded from.</param>
    /// <param name="processRunner">The injectable process-runner seam <c>ffprobe</c> is invoked through.</param>
    /// <param name="settings">The resolved <c>ffprobe</c> executable path, temp root, and process timeout.</param>
    public FfprobeVideoValidationProvider(IAssetStorage assetStorage, IProcessRunner processRunner, FfprobeProviderSettings settings)
    {
        ArgumentNullException.ThrowIfNull(assetStorage);
        ArgumentNullException.ThrowIfNull(processRunner);
        ArgumentNullException.ThrowIfNull(settings);
        _assetStorage = assetStorage;
        _processRunner = processRunner;
        _settings = settings;
    }

    /// <inheritdoc />
    public async Task<ProviderOutcome<VideoValidationResult>> ValidateAsync(
        VideoValidationRequest request,
        ProviderCallOptions options,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(options);

        Directory.CreateDirectory(_settings.TempRootPath);
        var tempDirectory = Path.Combine(_settings.TempRootPath, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDirectory);

        try
        {
            var canonicalPath = request.VideoAssetUri.IsAbsoluteUri
                ? request.VideoAssetUri.AbsoluteUri
                : request.VideoAssetUri.OriginalString;
            var metadataOutcome = await _assetStorage.GetMetadataAsync(canonicalPath, options, cancellationToken).ConfigureAwait(false);
            if (!metadataOutcome.IsSuccess)
            {
                return ProviderOutcome<VideoValidationResult>.Failed(metadataOutcome.Failure!);
            }

            if (!metadataOutcome.Value!.Exists || metadataOutcome.Value.Sha256Checksum is null)
            {
                return ProviderOutcome<VideoValidationResult>.Failed(ProviderFailure.Create(
                    ProviderFailureCategory.Validation,
                    ProviderName,
                    $"No asset exists at '{canonicalPath}'.",
                    options.CorrelationId,
                    DateTimeOffset.UtcNow));
            }

            var downloadOutcome = await _assetStorage
                .DownloadAsync(canonicalPath, metadataOutcome.Value.Sha256Checksum, options, cancellationToken)
                .ConfigureAwait(false);
            if (!downloadOutcome.IsSuccess)
            {
                return ProviderOutcome<VideoValidationResult>.Failed(downloadOutcome.Failure!);
            }

            var localPath = Path.Combine(tempDirectory, "candidate.mp4");
            await using (var download = downloadOutcome.Value!)
            await using (var file = File.Create(localPath))
            {
                await download.Content.CopyToAsync(file, cancellationToken).ConfigureAwait(false);
            }

            var runResult = await _processRunner.RunAsync(
                new ProcessRunRequest
                {
                    FileName = _settings.ExecutablePath,
                    Arguments = ["-v", "error", "-print_format", "json", "-show_format", "-show_streams", localPath],
                    WorkingDirectory = tempDirectory,
                    Timeout = _settings.ProcessTimeout
                },
                cancellationToken).ConfigureAwait(false);

            if (runResult.TimedOut)
            {
                return ProviderOutcome<VideoValidationResult>.Failed(ProviderFailure.Create(
                    ProviderFailureCategory.Transient,
                    ProviderName,
                    $"ffprobe timed out after {_settings.ProcessTimeout}.",
                    options.CorrelationId,
                    DateTimeOffset.UtcNow));
            }

            if (runResult.ExitCode != 0)
            {
                return ProviderOutcome<VideoValidationResult>.Success(new VideoValidationResult
                {
                    IsValid = false,
                    Findings = [$"ffprobe could not decode the video: {Tail(runResult.StandardError)}"]
                });
            }

            return ParseProbeOutput(runResult.StandardOutput);
        }
        finally
        {
            TryDeleteDirectory(tempDirectory);
        }
    }

    private static ProviderOutcome<VideoValidationResult> ParseProbeOutput(string json)
    {
        FfprobeOutputDto? probe;
        try
        {
            probe = JsonSerializer.Deserialize<FfprobeOutputDto>(json);
        }
        catch (JsonException)
        {
            probe = null;
        }

        if (probe?.Format?.Duration is null || probe.Streams is null)
        {
            return ProviderOutcome<VideoValidationResult>.Success(new VideoValidationResult
            {
                IsValid = false,
                Findings = ["ffprobe returned no readable stream/format information."]
            });
        }

        var videoStream = probe.Streams.FirstOrDefault(stream => stream.CodecType == "video");
        var hasAudio = probe.Streams.Any(stream => stream.CodecType == "audio");
        if (videoStream is null || !double.TryParse(probe.Format.Duration, out var durationSeconds))
        {
            return ProviderOutcome<VideoValidationResult>.Success(new VideoValidationResult
            {
                IsValid = false,
                Findings = ["The assembled video has no readable video stream."]
            });
        }

        return ProviderOutcome<VideoValidationResult>.Success(new VideoValidationResult
        {
            IsValid = true,
            Findings = [],
            ActualDuration = TimeSpan.FromSeconds(durationSeconds),
            HasAudio = hasAudio,
            Codec = videoStream.CodecName,
            Width = videoStream.Width,
            Height = videoStream.Height
        });
    }

    private static string Tail(string stderr) => stderr.Length > StderrTailLength ? stderr[^StderrTailLength..] : stderr;

    private static void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                Directory.Delete(path, recursive: true);
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    private sealed record FfprobeFormatDto([property: JsonPropertyName("duration")] string? Duration);

    private sealed record FfprobeStreamDto(
        [property: JsonPropertyName("codec_type")] string? CodecType,
        [property: JsonPropertyName("codec_name")] string? CodecName,
        [property: JsonPropertyName("width")] int? Width,
        [property: JsonPropertyName("height")] int? Height);

    private sealed record FfprobeOutputDto(
        [property: JsonPropertyName("format")] FfprobeFormatDto? Format,
        [property: JsonPropertyName("streams")] IReadOnlyList<FfprobeStreamDto>? Streams);
}
