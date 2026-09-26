using AutoCast.Application.Abstractions;
using AutoCast.Application.Channels;
using AutoCast.Application.Providers;
using AutoCast.Domain.Enums;
using AutoCast.Providers.Common;
using AutoCast.Tests.Domain;
using AutoCast.Tests.Support.Fakes;

namespace AutoCast.Tests.Application;

/// <summary>
/// Tests for <see cref="ChannelReadinessService"/> covering each individual gating failure
/// (missing/not-ready required providers, YouTube not connected) and the fully-ready path
/// (TASK-CHANNEL-06).
/// </summary>
public sealed class ChannelReadinessServiceTests
{
    private const string OwnerUserId = "owner-user";
    private const string OtherUserId = "other-user";
    private static readonly ProviderCallOptions Options = ProviderCallOptions.Create(TimeSpan.FromSeconds(5));

    [Fact]
    public async Task CheckReadinessAsync_reports_a_failure_per_unconfigured_required_provider_and_youtube()
    {
        var (service, _, channel, _) = CreateHarness();

        var result = await service.CheckReadinessAsync(channel.Id, OwnerUserId, Options, CancellationToken.None);

        Assert.False(result.IsReady);
        Assert.Contains(result.Failures, failure => failure.Rule == "Provider:LanguageModel");
        Assert.Contains(result.Failures, failure => failure.Rule == "Provider:Voice");
        Assert.Contains(result.Failures, failure => failure.Rule == "Provider:Video");
        Assert.Contains(result.Failures, failure => failure.Rule == ChannelReadinessService.YouTubeConnectionRule);
        Assert.Contains(result.Failures, failure => failure.Message.Contains("LanguageModel", StringComparison.Ordinal));
        Assert.Contains(result.Failures, failure => failure.Message.Contains("Voice", StringComparison.Ordinal));
        Assert.Contains(result.Failures, failure => failure.Message.Contains("Video", StringComparison.Ordinal));
        Assert.Contains(result.Failures, failure => failure.Message.Contains("YouTube", StringComparison.Ordinal));
    }

    [Fact]
    public async Task CheckReadinessAsync_reports_ready_when_every_required_provider_is_ready_and_youtube_is_connected()
    {
        var probes = new IProviderConnectivityProbe[]
        {
            new FakeProviderConnectivityProbe(ProviderKind.LanguageModel),
            new FakeProviderConnectivityProbe(ProviderKind.Voice),
            new FakeProviderConnectivityProbe(ProviderKind.Video)
        };
        var (service, configurationService, channel, youTube) = CreateHarness(probes);
        await configurationService.AddAsync(channel.Id, OwnerUserId, ProviderKind.LanguageModel, "openai", DomainTestData.At(1), CancellationToken.None);
        await configurationService.AddAsync(channel.Id, OwnerUserId, ProviderKind.Voice, "elevenlabs", DomainTestData.At(2), CancellationToken.None);
        await configurationService.AddAsync(channel.Id, OwnerUserId, ProviderKind.Video, "runpod", DomainTestData.At(3), CancellationToken.None);
        youTube.IsConnected = true;

        var result = await service.CheckReadinessAsync(channel.Id, OwnerUserId, Options, CancellationToken.None);

        Assert.True(result.IsReady);
        Assert.Empty(result.Failures);
    }

    [Fact]
    public async Task CheckReadinessAsync_reports_not_ready_when_a_configured_required_provider_is_not_ready()
    {
        var probe = new FakeProviderConnectivityProbe(ProviderKind.LanguageModel);
        probe.Behavior.Mode = FakeProviderBehaviorMode.Fail;
        probe.Behavior.FailureCategory = ProviderFailureCategory.Permanent;
        var (service, configurationService, channel, youTube) = CreateHarness(probe);
        await configurationService.AddAsync(channel.Id, OwnerUserId, ProviderKind.LanguageModel, "openai", DomainTestData.At(1), CancellationToken.None);
        youTube.IsConnected = true;

        var result = await service.CheckReadinessAsync(channel.Id, OwnerUserId, Options, CancellationToken.None);

        Assert.False(result.IsReady);
        Assert.Contains(result.Failures, failure => failure.Rule == "Provider:LanguageModel");
        Assert.Contains(result.Failures, failure => failure.Message.Contains("LanguageModel", StringComparison.Ordinal));
    }

    [Fact]
    public async Task CheckReadinessAsync_reports_only_the_youtube_failure_when_every_provider_is_ready()
    {
        var probes = new IProviderConnectivityProbe[]
        {
            new FakeProviderConnectivityProbe(ProviderKind.LanguageModel),
            new FakeProviderConnectivityProbe(ProviderKind.Voice),
            new FakeProviderConnectivityProbe(ProviderKind.Video)
        };
        var (service, configurationService, channel, youTube) = CreateHarness(probes);
        await configurationService.AddAsync(channel.Id, OwnerUserId, ProviderKind.LanguageModel, "openai", DomainTestData.At(1), CancellationToken.None);
        await configurationService.AddAsync(channel.Id, OwnerUserId, ProviderKind.Voice, "elevenlabs", DomainTestData.At(2), CancellationToken.None);
        await configurationService.AddAsync(channel.Id, OwnerUserId, ProviderKind.Video, "runpod", DomainTestData.At(3), CancellationToken.None);
        youTube.IsConnected = false;

        var result = await service.CheckReadinessAsync(channel.Id, OwnerUserId, Options, CancellationToken.None);

        Assert.False(result.IsReady);
        var failure = Assert.Single(result.Failures);
        Assert.Equal(ChannelReadinessService.YouTubeConnectionRule, failure.Rule);
        Assert.Contains("YouTube", failure.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task CheckReadinessAsync_throws_channel_not_found_for_a_non_owning_actor()
    {
        var (service, _, channel, _) = CreateHarness();

        await Assert.ThrowsAsync<ChannelNotFoundException>(
            () => service.CheckReadinessAsync(channel.Id, OtherUserId, Options, CancellationToken.None));
    }

    [Fact]
    public async Task CheckReadinessAsync_throws_channel_not_found_when_the_channel_does_not_exist()
    {
        var (service, _, _, _) = CreateHarness();

        await Assert.ThrowsAsync<ChannelNotFoundException>(
            () => service.CheckReadinessAsync(Guid.NewGuid(), OwnerUserId, Options, CancellationToken.None));
    }

    [Fact]
    public async Task CheckReadinessAsync_does_not_reveal_whether_a_channel_owned_by_someone_else_exists()
    {
        // Same requirement as ChannelServiceTests: a channel owned by a different user must be
        // indistinguishable from one that does not exist at all (TASK-CHANNEL-05).
        var (service, _, channel, _) = CreateHarness();

        var crossUserException = await Assert.ThrowsAsync<ChannelNotFoundException>(
            () => service.CheckReadinessAsync(channel.Id, OtherUserId, Options, CancellationToken.None));

        var missingChannelException = await Assert.ThrowsAsync<ChannelNotFoundException>(
            () => service.CheckReadinessAsync(Guid.NewGuid(), OtherUserId, Options, CancellationToken.None));

        Assert.Equal(missingChannelException.Message, crossUserException.Message);
    }

    private static (
        ChannelReadinessService Service,
        ProviderConfigurationService ConfigurationService,
        AutoCast.Domain.Channels.Channel Channel,
        FakeYouTubeConnectionStatusProvider YouTube) CreateHarness(params IProviderConnectivityProbe[] probes)
    {
        var repository = new InMemoryChannelRepository();
        var channel = DomainTestData.CreateChannel(OwnerUserId);
        repository.Seed(channel);
        var configurationService = new ProviderConfigurationService(repository);
        var providerReadinessService = new ProviderReadinessService(configurationService, new FakeSecretResolver(), probes);
        var youTube = new FakeYouTubeConnectionStatusProvider();
        var service = new ChannelReadinessService(repository, providerReadinessService, youTube);
        return (service, configurationService, channel, youTube);
    }
}
