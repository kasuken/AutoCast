using System.Text.Json;
using AutoCast.Infrastructure.Storage;
using AutoCast.Providers.Assembly;
using AutoCast.Providers.Common;
using AutoCast.Providers.Storage;
using AutoCast.Tests.Support.Fakes;

namespace AutoCast.Tests.Providers;

public sealed class FfprobeVideoValidationProviderTests : IDisposable
{
    private static readonly ProviderCallOptions Options = ProviderCallOptions.Create(TimeSpan.FromSeconds(30));

    private readonly string _storageRoot = Path.Combine(Path.GetTempPath(), "autocast-tests", Guid.NewGuid().ToString("N"));
    private readonly string _tempRoot = Path.Combine(Path.GetTempPath(), "autocast-tests", Guid.NewGuid().ToString("N"));

    [Fact]
    public async Task ValidateAsync_WhenProbeSucceeds_ReportsDurationAudioCodecAndResolution()
    {
        var storage = new LocalFileSystemAssetStorage(_storageRoot);
        await SeedAsync(storage, "video.mp4", [1, 2, 3]);
        var runner = new FakeProcessRunner
        {
            Result = new ProcessRunResult
            {
                ExitCode = 0,
                TimedOut = false,
                StandardError = string.Empty,
                StandardOutput = JsonSerializer.Serialize(new
                {
                    format = new { duration = "12.5" },
                    streams = new object[]
                    {
                        new { codec_type = "video", codec_name = "h264", width = 1920, height = 1080 },
                        new { codec_type = "audio", codec_name = "aac" }
                    }
                })
            }
        };
        var provider = CreateProvider(storage, runner);

        var outcome = await provider.ValidateAsync(Request(), Options, CancellationToken.None);

        Assert.True(outcome.IsSuccess);
        var result = outcome.Value!;
        Assert.True(result.IsValid);
        Assert.Equal(TimeSpan.FromSeconds(12.5), result.ActualDuration);
        Assert.True(result.HasAudio);
        Assert.Equal("h264", result.Codec);
        Assert.Equal(1920, result.Width);
        Assert.Equal(1080, result.Height);
    }

    [Fact]
    public async Task ValidateAsync_WhenVideoHasNoAudioStream_ReportsHasAudioFalse()
    {
        var storage = new LocalFileSystemAssetStorage(_storageRoot);
        await SeedAsync(storage, "video.mp4", [1]);
        var runner = new FakeProcessRunner
        {
            Result = new ProcessRunResult
            {
                ExitCode = 0,
                TimedOut = false,
                StandardError = string.Empty,
                StandardOutput = JsonSerializer.Serialize(new
                {
                    format = new { duration = "5.0" },
                    streams = new object[] { new { codec_type = "video", codec_name = "h264" } }
                })
            }
        };
        var provider = CreateProvider(storage, runner);

        var outcome = await provider.ValidateAsync(Request(), Options, CancellationToken.None);

        Assert.True(outcome.IsSuccess);
        Assert.False(outcome.Value!.HasAudio);
    }

    [Fact]
    public async Task ValidateAsync_WhenFfprobeExitsNonZero_ReturnsCorruptFindingRatherThanFailure()
    {
        var storage = new LocalFileSystemAssetStorage(_storageRoot);
        await SeedAsync(storage, "video.mp4", [1]);
        var runner = new FakeProcessRunner
        {
            Result = new ProcessRunResult
            {
                ExitCode = 1,
                TimedOut = false,
                StandardError = "moov atom not found"
            }
        };
        var provider = CreateProvider(storage, runner);

        var outcome = await provider.ValidateAsync(Request(), Options, CancellationToken.None);

        Assert.True(outcome.IsSuccess); // a corrupt file is a finding, not a provider-call failure
        Assert.False(outcome.Value!.IsValid);
        Assert.Contains(outcome.Value.Findings, f => f.Contains("moov atom", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ValidateAsync_WhenFfprobeTimesOut_FailsWithTransientCategory()
    {
        var storage = new LocalFileSystemAssetStorage(_storageRoot);
        await SeedAsync(storage, "video.mp4", [1]);
        var runner = new FakeProcessRunner
        {
            Result = new ProcessRunResult { ExitCode = null, TimedOut = true, StandardError = string.Empty }
        };
        var provider = CreateProvider(storage, runner);

        var outcome = await provider.ValidateAsync(Request(), Options, CancellationToken.None);

        Assert.False(outcome.IsSuccess);
        Assert.Equal(ProviderFailureCategory.Transient, outcome.Failure!.Category);
    }

    [Fact]
    public async Task ValidateAsync_WhenAssetIsMissing_FailsWithoutInvokingFfprobe()
    {
        var storage = new LocalFileSystemAssetStorage(_storageRoot);
        var runner = new FakeProcessRunner();
        var provider = CreateProvider(storage, runner);

        var outcome = await provider.ValidateAsync(Request(), Options, CancellationToken.None);

        Assert.False(outcome.IsSuccess);
        Assert.Empty(runner.Requests);
    }

    private async Task SeedAsync(LocalFileSystemAssetStorage storage, string path, byte[] content)
    {
        using var stream = new MemoryStream(content);
        var outcome = await storage.UploadAsync(
            new AssetUploadRequest { CanonicalPath = path, Content = stream, MediaType = "video/mp4" }, Options, CancellationToken.None);
        Assert.True(outcome.IsSuccess);
    }

    private static VideoValidationRequest Request() => new()
    {
        VersionNumber = 1,
        VideoAssetUri = new Uri("video.mp4", UriKind.Relative),
        ExpectedDurationSeconds = 12,
        ExpectedSceneCount = 2
    };

    private FfprobeVideoValidationProvider CreateProvider(LocalFileSystemAssetStorage storage, FakeProcessRunner runner) =>
        new(storage, runner, new FfprobeProviderSettings("ffprobe", _tempRoot, TimeSpan.FromMinutes(1)));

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
