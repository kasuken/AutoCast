using AutoCast.Infrastructure.Storage;
using AutoCast.Providers.Assembly;
using AutoCast.Providers.Common;
using AutoCast.Providers.Storage;
using AutoCast.Tests.Support.Fakes;

namespace AutoCast.Tests.Providers;

public sealed class FfmpegVideoAssemblyProviderTests : IDisposable
{
    private static readonly ProviderCallOptions Options = ProviderCallOptions.Create(TimeSpan.FromSeconds(30));

    private readonly string _storageRoot = Path.Combine(Path.GetTempPath(), "autocast-tests", Guid.NewGuid().ToString("N"));
    private readonly string _tempRoot = Path.Combine(Path.GetTempPath(), "autocast-tests", Guid.NewGuid().ToString("N"));

    [Fact]
    public async Task AssembleAsync_WithoutCaptions_BuildsExpectedConcatAndMuxArguments()
    {
        var storage = new LocalFileSystemAssetStorage(_storageRoot);
        await SeedAsync(storage, "clip1.mp4", [1, 1]);
        await SeedAsync(storage, "clip2.mp4", [2, 2]);
        await SeedAsync(storage, "narration.mp3", [9, 9, 9]);
        var runner = new FakeProcessRunner
        {
            Result = new ProcessRunResult { ExitCode = 0, TimedOut = false, StandardError = string.Empty }
        };
        string[]? listContent = null;
        runner.OnRun = request =>
        {
            listContent = File.ReadAllLines(Path.Combine(request.WorkingDirectory, "list.txt"));
            File.WriteAllBytes(Path.Combine(request.WorkingDirectory, "video.mp4"), [1, 2, 3]);
        };
        var provider = CreateProvider(storage, runner);

        var outcome = await provider.AssembleAsync(Request(includeCaptions: false), Options, CancellationToken.None);

        Assert.True(outcome.IsSuccess);
        Assert.Equal("video/mp4", outcome.Value!.ContentType);
        Assert.Equal(TimeSpan.FromSeconds(12), outcome.Value.Duration); // 6 + 6 seconds

        var request = Assert.Single(runner.Requests);
        Assert.Equal("ffmpeg", request.FileName);
        Assert.Equal(
            new[] { "-y", "-f", "concat", "-safe", "0", "-i", "list.txt", "-i", "narration.mp3", "-map", "0:v", "-map", "1:a", "-c:v", "copy", "-c:a", "aac", "-shortest", Path.Combine(request.WorkingDirectory, "video.mp4") },
            request.Arguments);

        Assert.Equal(["file 'clip_000.mp4'", "file 'clip_001.mp4'"], listContent!);

        // The per-call temp directory is always cleaned up afterward.
        Assert.False(Directory.Exists(request.WorkingDirectory));
    }

    [Fact]
    public async Task AssembleAsync_WithCaptions_IncludesSubtitleMappingArguments()
    {
        var storage = new LocalFileSystemAssetStorage(_storageRoot);
        await SeedAsync(storage, "clip1.mp4", [1]);
        await SeedAsync(storage, "narration.mp3", [9]);
        await SeedAsync(storage, "captions.srt", [5]);
        var runner = new FakeProcessRunner();
        runner.OnRun = request => File.WriteAllBytes(Path.Combine(request.WorkingDirectory, "video.mp4"), [1]);
        var provider = CreateProvider(storage, runner);

        var outcome = await provider.AssembleAsync(Request(includeCaptions: true, clipCount: 1), Options, CancellationToken.None);

        Assert.True(outcome.IsSuccess);
        var request = Assert.Single(runner.Requests);
        Assert.Contains("captions.srt", request.Arguments);
        Assert.Contains("mov_text", request.Arguments);
        Assert.Contains("2:s", request.Arguments);
    }

    [Fact]
    public async Task AssembleAsync_WhenFfmpegTimesOut_FailsWithTransientCategoryAndStderrTail()
    {
        var storage = new LocalFileSystemAssetStorage(_storageRoot);
        await SeedAsync(storage, "clip1.mp4", [1]);
        await SeedAsync(storage, "narration.mp3", [9]);
        var runner = new FakeProcessRunner
        {
            Result = new ProcessRunResult { ExitCode = null, TimedOut = true, StandardError = "hung on frame 42" }
        };
        var provider = CreateProvider(storage, runner);

        var outcome = await provider.AssembleAsync(Request(includeCaptions: false, clipCount: 1), Options, CancellationToken.None);

        Assert.False(outcome.IsSuccess);
        Assert.Equal(ProviderFailureCategory.Transient, outcome.Failure!.Category);
        Assert.Contains("hung on frame 42", outcome.Failure.Message, StringComparison.Ordinal);
        Assert.False(Directory.Exists(_tempRoot) && Directory.GetDirectories(_tempRoot).Length > 0);
    }

    [Fact]
    public async Task AssembleAsync_WhenFfmpegExitsNonZero_FailsWithValidationCategoryAndStderrTail()
    {
        var storage = new LocalFileSystemAssetStorage(_storageRoot);
        await SeedAsync(storage, "clip1.mp4", [1]);
        await SeedAsync(storage, "narration.mp3", [9]);
        var runner = new FakeProcessRunner
        {
            Result = new ProcessRunResult { ExitCode = 1, TimedOut = false, StandardError = "Invalid data found" }
        };
        var provider = CreateProvider(storage, runner);

        var outcome = await provider.AssembleAsync(Request(includeCaptions: false, clipCount: 1), Options, CancellationToken.None);

        Assert.False(outcome.IsSuccess);
        Assert.Equal(ProviderFailureCategory.Validation, outcome.Failure!.Category);
        Assert.Contains("Invalid data found", outcome.Failure.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AssembleAsync_WhenOutputFileIsMissing_FailsExplicitly()
    {
        var storage = new LocalFileSystemAssetStorage(_storageRoot);
        await SeedAsync(storage, "clip1.mp4", [1]);
        await SeedAsync(storage, "narration.mp3", [9]);
        var runner = new FakeProcessRunner(); // exit 0 but never writes video.mp4
        var provider = CreateProvider(storage, runner);

        var outcome = await provider.AssembleAsync(Request(includeCaptions: false, clipCount: 1), Options, CancellationToken.None);

        Assert.False(outcome.IsSuccess);
        Assert.Equal(ProviderFailureCategory.Validation, outcome.Failure!.Category);
    }

    [Fact]
    public async Task AssembleAsync_WhenAClipAssetIsMissing_FailsWithoutInvokingFfmpeg()
    {
        var storage = new LocalFileSystemAssetStorage(_storageRoot);
        // No clip seeded at all - narration exists but the clip does not.
        await SeedAsync(storage, "narration.mp3", [9]);
        var runner = new FakeProcessRunner();
        var provider = CreateProvider(storage, runner);

        var outcome = await provider.AssembleAsync(Request(includeCaptions: false, clipCount: 1), Options, CancellationToken.None);

        Assert.False(outcome.IsSuccess);
        Assert.Empty(runner.Requests);
    }

    [Fact]
    public async Task AssembleAsync_WhenNoClipsProvided_FailsExplicitlyWithoutTouchingStorage()
    {
        var storage = new LocalFileSystemAssetStorage(_storageRoot);
        var runner = new FakeProcessRunner();
        var provider = CreateProvider(storage, runner);
        var request = new VideoAssemblyRequest
        {
            VersionNumber = 1,
            Clips = [],
            NarrationAssetUri = new Uri("narration.mp3", UriKind.Relative)
        };

        var outcome = await provider.AssembleAsync(request, Options, CancellationToken.None);

        Assert.False(outcome.IsSuccess);
        Assert.Empty(runner.Requests);
    }

    private async Task SeedAsync(LocalFileSystemAssetStorage storage, string path, byte[] content)
    {
        using var stream = new MemoryStream(content);
        var outcome = await storage.UploadAsync(
            new AssetUploadRequest { CanonicalPath = path, Content = stream, MediaType = "application/octet-stream" },
            Options,
            CancellationToken.None);
        Assert.True(outcome.IsSuccess);
    }

    private static VideoAssemblyRequest Request(bool includeCaptions, int clipCount = 2) => new()
    {
        VersionNumber = 1,
        Clips = Enumerable.Range(1, clipCount)
            .Select(order => new VideoAssemblyClipInput
            {
                SceneId = Guid.NewGuid(),
                Order = order,
                ClipAssetUri = new Uri($"clip{order}.mp4", UriKind.Relative),
                DurationSeconds = 6
            })
            .ToArray(),
        NarrationAssetUri = new Uri("narration.mp3", UriKind.Relative),
        CaptionsAssetUri = includeCaptions ? new Uri("captions.srt", UriKind.Relative) : null
    };

    private FfmpegVideoAssemblyProvider CreateProvider(LocalFileSystemAssetStorage storage, FakeProcessRunner runner) =>
        new(storage, runner, new FfmpegProviderSettings("ffmpeg", _tempRoot, TimeSpan.FromMinutes(5)));

    public void Dispose()
    {
        if (Directory.Exists(_storageRoot))
        {
            Directory.Delete(_storageRoot, recursive: true);
        }

        if (Directory.Exists(_tempRoot))
        {
            Directory.Delete(_tempRoot, recursive: true);
        }
    }
}
