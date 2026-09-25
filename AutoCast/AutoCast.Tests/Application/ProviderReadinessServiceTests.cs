using AutoCast.Application.Providers;
using AutoCast.Domain.Enums;
using AutoCast.Providers.Common;
using AutoCast.Tests.Domain;
using AutoCast.Tests.Support.Fakes;

namespace AutoCast.Tests.Application;

/// <summary>
/// Tests for <see cref="ProviderReadinessService"/> covering the missing-secret,
/// no-probe-registered, and every mapped connectivity outcome path (TASK-PROV-08), plus the
/// requirement that disabled provider configurations are excluded from results.
/// </summary>
public sealed class ProviderReadinessServiceTests
{
    private const string OwnerUserId = "owner-user";
    private static readonly ProviderCallOptions Options = ProviderCallOptions.Create(TimeSpan.FromSeconds(5));

    [Fact]
    public async Task CheckChannelReadinessAsync_returns_missing_configuration_when_a_secret_reference_cannot_be_resolved()
    {
        var (readiness, configurationService, channel, _) = CreateHarness();
        var configuration = await configurationService.AddAsync(
            channel.Id, OwnerUserId, ProviderKind.LanguageModel, "openai", DomainTestData.At(1), CancellationToken.None);
        await configurationService.SetSecretReferenceAsync(
            channel.Id, OwnerUserId, configuration.Id, "apiKey", "openai-api-key", DomainTestData.At(2), CancellationToken.None);
        // Intentionally not configured on the fake secret resolver, so resolution fails.

        var results = await readiness.CheckChannelReadinessAsync(channel.Id, OwnerUserId, Options, CancellationToken.None);

        var result = Assert.Single(results);
        Assert.Equal(ProviderReadinessStatus.MissingConfiguration, result.Status);
        Assert.Contains(result.Details, detail => detail.Contains("apiKey", StringComparison.Ordinal));
    }

    [Fact]
    public async Task CheckChannelReadinessAsync_returns_unavailable_when_no_probe_is_registered_for_the_kind()
    {
        var (readiness, configurationService, channel, _) = CreateHarness();
        await configurationService.AddAsync(
            channel.Id, OwnerUserId, ProviderKind.Voice, "elevenlabs", DomainTestData.At(1), CancellationToken.None);

        var results = await readiness.CheckChannelReadinessAsync(channel.Id, OwnerUserId, Options, CancellationToken.None);

        var result = Assert.Single(results);
        Assert.Equal(ProviderReadinessStatus.Unavailable, result.Status);
        Assert.NotEqual(ProviderReadinessStatus.Ready, result.Status);
    }

    [Fact]
    public async Task CheckChannelReadinessAsync_returns_ready_when_the_probe_succeeds()
    {
        var probe = new FakeProviderConnectivityProbe(ProviderKind.Image);
        var (readiness, configurationService, channel, _) = CreateHarness(probe);
        await configurationService.AddAsync(
            channel.Id, OwnerUserId, ProviderKind.Image, "stability-ai", DomainTestData.At(1), CancellationToken.None);

        var results = await readiness.CheckChannelReadinessAsync(channel.Id, OwnerUserId, Options, CancellationToken.None);

        Assert.Equal(ProviderReadinessStatus.Ready, Assert.Single(results).Status);
    }

    [Fact]
    public async Task CheckChannelReadinessAsync_maps_a_permanent_probe_failure_to_authorization_failed()
    {
        var probe = new FakeProviderConnectivityProbe(ProviderKind.Video);
        probe.Behavior.Mode = FakeProviderBehaviorMode.Fail;
        probe.Behavior.FailureCategory = ProviderFailureCategory.Permanent;
        var (readiness, configurationService, channel, _) = CreateHarness(probe);
        await configurationService.AddAsync(
            channel.Id, OwnerUserId, ProviderKind.Video, "runpod", DomainTestData.At(1), CancellationToken.None);

        var results = await readiness.CheckChannelReadinessAsync(channel.Id, OwnerUserId, Options, CancellationToken.None);

        Assert.Equal(ProviderReadinessStatus.AuthorizationFailed, Assert.Single(results).Status);
    }

    [Fact]
    public async Task CheckChannelReadinessAsync_maps_a_rate_limited_probe_failure_to_quota_exceeded()
    {
        var probe = new FakeProviderConnectivityProbe(ProviderKind.Research);
        probe.Behavior.Mode = FakeProviderBehaviorMode.Fail;
        probe.Behavior.FailureCategory = ProviderFailureCategory.RateLimited;
        var (readiness, configurationService, channel, _) = CreateHarness(probe);
        await configurationService.AddAsync(
            channel.Id, OwnerUserId, ProviderKind.Research, "perplexity", DomainTestData.At(1), CancellationToken.None);

        var results = await readiness.CheckChannelReadinessAsync(channel.Id, OwnerUserId, Options, CancellationToken.None);

        Assert.Equal(ProviderReadinessStatus.QuotaExceeded, Assert.Single(results).Status);
    }

    [Fact]
    public async Task CheckChannelReadinessAsync_maps_a_transient_probe_failure_to_unavailable()
    {
        var probe = new FakeProviderConnectivityProbe(ProviderKind.Thumbnail);
        probe.Behavior.Mode = FakeProviderBehaviorMode.Fail;
        probe.Behavior.FailureCategory = ProviderFailureCategory.Transient;
        var (readiness, configurationService, channel, _) = CreateHarness(probe);
        await configurationService.AddAsync(
            channel.Id, OwnerUserId, ProviderKind.Thumbnail, "thumbnail-ai", DomainTestData.At(1), CancellationToken.None);

        var results = await readiness.CheckChannelReadinessAsync(channel.Id, OwnerUserId, Options, CancellationToken.None);

        Assert.Equal(ProviderReadinessStatus.Unavailable, Assert.Single(results).Status);
    }

    [Fact]
    public async Task CheckChannelReadinessAsync_excludes_disabled_provider_configurations()
    {
        var probe = new FakeProviderConnectivityProbe(ProviderKind.Image);
        var (readiness, configurationService, channel, _) = CreateHarness(probe);
        var configuration = await configurationService.AddAsync(
            channel.Id, OwnerUserId, ProviderKind.Image, "stability-ai", DomainTestData.At(1), CancellationToken.None);
        await configurationService.SetEnabledAsync(
            channel.Id, OwnerUserId, configuration.Id, isEnabled: false, DomainTestData.At(2), CancellationToken.None);

        var results = await readiness.CheckChannelReadinessAsync(channel.Id, OwnerUserId, Options, CancellationToken.None);

        Assert.Empty(results);
    }

    private static (
        ProviderReadinessService Readiness,
        ProviderConfigurationService ConfigurationService,
        AutoCast.Domain.Channels.Channel Channel,
        FakeSecretResolver SecretResolver) CreateHarness(params IProviderConnectivityProbe[] probes)
    {
        var repository = new InMemoryChannelRepository();
        var channel = DomainTestData.CreateChannel(OwnerUserId);
        repository.Seed(channel);
        var configurationService = new ProviderConfigurationService(repository);
        var secretResolver = new FakeSecretResolver();
        var readiness = new ProviderReadinessService(configurationService, secretResolver, probes);
        return (readiness, configurationService, channel, secretResolver);
    }
}
