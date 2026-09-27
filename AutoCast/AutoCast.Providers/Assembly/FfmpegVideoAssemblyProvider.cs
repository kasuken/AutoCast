using AutoCast.Providers.Common;
using AutoCast.Providers.Storage;

namespace AutoCast.Providers.Assembly;

/// <summary>
/// The <see cref="IVideoAssemblyProvider"/> implementation (TASK-MEDIA-07): downloads the ordered
/// scene clips and narration audio to a dedicated per-call temp directory via
/// <see cref="IAssetStorage"/>, concatenates the clips with ffmpeg's concat demuxer, muxes in the
/// narration audio track, and returns the assembled <c>video.mp4</c> bytes - per DISC-05 exactly.
/// </summary>
/// <remarks>
/// <para>
/// <b>Approach.</b> A concat-demuxer invocation is used rather than the filter-graph
/// <c>concat</c> filter: the clips are listed, one <c>file '...'</c> line each, in a small
/// <c>list.txt</c> alongside them, and a single <c>ffmpeg</c> invocation takes that list as one
/// input and the narration file as a second input, copies the concatenated video stream
/// (<c>-c:v copy</c>, no re-encode - all clips are already Wan 2.2's own MP4 output) and
/// transcodes the narration to AAC for the container, trimming the muxed output to the shorter
/// of the two streams so trailing silence never pads the result if narration and total clip
/// length were not tuned to match exactly.
/// </para>
/// <para>
/// <b>Captions.</b> <see cref="VideoAssemblyRequest.CaptionsAssetUri"/> is optional; a
/// not-yet-implemented captions epic (TASK-META-06) means it is normally <see langword="null"/>,
/// and this provider works correctly in that case by simply omitting a subtitle input/stream from
/// the ffmpeg invocation. When present, it is downloaded and muxed in as a soft (selectable)
/// subtitle track rather than burned in, so the base video is unaffected either way.
/// </para>
/// <para>
/// <b>Canonical paths, not checksums.</b> <see cref="VideoAssemblyClipInput.ClipAssetUri"/> and
/// <see cref="VideoAssemblyRequest.NarrationAssetUri"/> carry only a location, not the checksum
/// <see cref="IAssetStorage.DownloadAsync"/> requires to verify content; this provider first reads
/// each asset's current <see cref="AssetMetadata"/> (which reports its checksum) and then downloads
/// against that same checksum, rather than skipping verification altogether.
/// </para>
/// <para>
/// <b>Cleanup.</b> The per-call temp directory is always deleted in a <c>finally</c> block, whether
/// assembly succeeds or fails, so disk usage never accumulates across renders (DISC-05).
/// </para>
/// </remarks>
public sealed class FfmpegVideoAssemblyProvider : IVideoAssemblyProvider
{
    /// <summary>The provider name recorded on every <see cref="ProviderFailure"/> and used for telemetry.</summary>
    public const string ProviderName = "FfmpegVideoAssemblyProvider";

    private const int StderrTailLength = 4000;

    private readonly IAssetStorage _assetStorage;
    private readonly IProcessRunner _processRunner;
    private readonly FfmpegProviderSettings _settings;

    /// <summary>Creates an <see cref="FfmpegVideoAssemblyProvider"/>.</summary>
    /// <param name="assetStorage">The storage layer clips/narration/captions are downloaded from.</param>
    /// <param name="processRunner">The injectable process-runner seam <c>ffmpeg</c> is invoked through.</param>
    /// <param name="settings">The resolved <c>ffmpeg</c> executable path, temp root, and process timeout.</param>
    public FfmpegVideoAssemblyProvider(IAssetStorage assetStorage, IProcessRunner processRunner, FfmpegProviderSettings settings)
    {
        ArgumentNullException.ThrowIfNull(assetStorage);
        ArgumentNullException.ThrowIfNull(processRunner);
        ArgumentNullException.ThrowIfNull(settings);
        _assetStorage = assetStorage;
        _processRunner = processRunner;
        _settings = settings;
    }

    /// <inheritdoc />
    public async Task<ProviderOutcome<VideoAssemblyResult>> AssembleAsync(
        VideoAssemblyRequest request,
        ProviderCallOptions options,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(options);

        if (request.Clips.Count == 0)
        {
            return Failed(options.CorrelationId, "At least one clip is required to assemble a video.");
        }

        Directory.CreateDirectory(_settings.TempRootPath);
        var tempDirectory = Path.Combine(_settings.TempRootPath, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDirectory);

        try
        {
            var orderedClips = request.Clips.OrderBy(clip => clip.Order).ToArray();
            var clipPaths = new List<string>();
            for (var index = 0; index < orderedClips.Length; index++)
            {
                var localPath = Path.Combine(tempDirectory, $"clip_{index:D3}.mp4");
                var downloadOutcome = await DownloadToFileAsync(
                    orderedClips[index].ClipAssetUri, localPath, options, cancellationToken).ConfigureAwait(false);
                if (downloadOutcome is { } failure)
                {
                    return ProviderOutcome<VideoAssemblyResult>.Failed(failure);
                }

                clipPaths.Add(localPath);
            }

            var narrationPath = Path.Combine(tempDirectory, "narration.mp3");
            var narrationOutcome = await DownloadToFileAsync(request.NarrationAssetUri, narrationPath, options, cancellationToken)
                .ConfigureAwait(false);
            if (narrationOutcome is { } narrationFailure)
            {
                return ProviderOutcome<VideoAssemblyResult>.Failed(narrationFailure);
            }

            string? captionsPath = null;
            if (request.CaptionsAssetUri is { } captionsUri)
            {
                captionsPath = Path.Combine(tempDirectory, "captions.srt");
                var captionsOutcome = await DownloadToFileAsync(captionsUri, captionsPath, options, cancellationToken)
                    .ConfigureAwait(false);
                if (captionsOutcome is { } captionsFailure)
                {
                    return ProviderOutcome<VideoAssemblyResult>.Failed(captionsFailure);
                }
            }

            var listPath = Path.Combine(tempDirectory, "list.txt");
            await File.WriteAllLinesAsync(
                listPath,
                clipPaths.Select(path => $"file '{Path.GetFileName(path)}'"),
                cancellationToken).ConfigureAwait(false);

            var outputPath = Path.Combine(tempDirectory, "video.mp4");
            var arguments = BuildArguments(captionsPath is not null, outputPath);
            var runResult = await _processRunner.RunAsync(
                new ProcessRunRequest
                {
                    FileName = _settings.ExecutablePath,
                    Arguments = arguments,
                    WorkingDirectory = tempDirectory,
                    Timeout = _settings.ProcessTimeout
                },
                cancellationToken).ConfigureAwait(false);

            if (runResult.TimedOut)
            {
                return Failed(
                    options.CorrelationId,
                    $"ffmpeg timed out after {_settings.ProcessTimeout}. stderr: {Tail(runResult.StandardError)}",
                    ProviderFailureCategory.Transient);
            }

            if (runResult.ExitCode != 0)
            {
                return Failed(
                    options.CorrelationId,
                    $"ffmpeg exited with code {runResult.ExitCode}. stderr: {Tail(runResult.StandardError)}");
            }

            if (!File.Exists(outputPath))
            {
                return Failed(options.CorrelationId, $"ffmpeg reported success but produced no output file. stderr: {Tail(runResult.StandardError)}");
            }

            var videoBytes = await File.ReadAllBytesAsync(outputPath, cancellationToken).ConfigureAwait(false);
            if (videoBytes.Length == 0)
            {
                return Failed(options.CorrelationId, "ffmpeg produced an empty output file.");
            }

            return ProviderOutcome<VideoAssemblyResult>.Success(new VideoAssemblyResult
            {
                VideoContent = videoBytes,
                ContentType = "video/mp4",
                Duration = TimeSpan.FromSeconds(orderedClips.Sum(clip => clip.DurationSeconds))
            });
        }
        finally
        {
            TryDeleteDirectory(tempDirectory);
        }
    }

    private static List<string> BuildArguments(bool hasCaptions, string outputPath)
    {
        var arguments = new List<string>
        {
            "-y",
            "-f", "concat",
            "-safe", "0",
            "-i", "list.txt",
            "-i", "narration.mp3"
        };

        if (hasCaptions)
        {
            arguments.AddRange(["-i", "captions.srt"]);
            arguments.AddRange([
                "-map", "0:v",
                "-map", "1:a",
                "-map", "2:s",
                "-c:v", "copy",
                "-c:a", "aac",
                "-c:s", "mov_text"
            ]);
        }
        else
        {
            arguments.AddRange([
                "-map", "0:v",
                "-map", "1:a",
                "-c:v", "copy",
                "-c:a", "aac"
            ]);
        }

        arguments.AddRange(["-shortest", outputPath]);
        return arguments;
    }

    private async Task<ProviderFailure?> DownloadToFileAsync(
        Uri assetUri, string localPath, ProviderCallOptions options, CancellationToken cancellationToken)
    {
        var canonicalPath = ResolveCanonicalPath(assetUri);
        var metadataOutcome = await _assetStorage.GetMetadataAsync(canonicalPath, options, cancellationToken).ConfigureAwait(false);
        if (!metadataOutcome.IsSuccess)
        {
            return metadataOutcome.Failure;
        }

        if (!metadataOutcome.Value!.Exists || metadataOutcome.Value.Sha256Checksum is null)
        {
            return ProviderFailure.Create(
                ProviderFailureCategory.Validation,
                ProviderName,
                $"No asset exists at '{canonicalPath}'.",
                options.CorrelationId,
                DateTimeOffset.UtcNow);
        }

        var downloadOutcome = await _assetStorage
            .DownloadAsync(canonicalPath, metadataOutcome.Value.Sha256Checksum, options, cancellationToken)
            .ConfigureAwait(false);
        if (!downloadOutcome.IsSuccess)
        {
            return downloadOutcome.Failure;
        }

        await using var download = downloadOutcome.Value!;
        await using var file = File.Create(localPath);
        await download.Content.CopyToAsync(file, cancellationToken).ConfigureAwait(false);
        return null;
    }

    private static string ResolveCanonicalPath(Uri assetUri) =>
        assetUri.IsAbsoluteUri ? assetUri.AbsoluteUri : assetUri.OriginalString;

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
            // Best-effort cleanup; a locked file on a transient OS hiccup must never fail the
            // already-decided assembly outcome.
        }
        catch (UnauthorizedAccessException)
        {
            // As above.
        }
    }

    private static ProviderOutcome<VideoAssemblyResult> Failed(
        Guid correlationId, string message, ProviderFailureCategory category = ProviderFailureCategory.Validation) =>
        ProviderOutcome<VideoAssemblyResult>.Failed(ProviderFailure.Create(
            category, ProviderName, message, correlationId, DateTimeOffset.UtcNow));
}
