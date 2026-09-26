using AutoCast.Application.Providers;
using AutoCast.Domain.Enums;
using AutoCast.Infrastructure.HealthChecks;
using AutoCast.Tests.Domain;
using AutoCast.Tests.Support.Fakes;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Logging.Abstractions;

namespace AutoCast.Tests.Infrastructure.HealthChecks;

/// <summary>
/// Covers TASK-OBS-04's requirement that an entirely unconfigured critical provider (a fresh
/// install) never fails readiness, while a critical provider the operator has enabled but left
/// broken is surfaced as <see cref="HealthStatus.Degraded"/> (a noncritical outage, since AGENTS.md
/// assumes external AI/media providers will fail) rather than <see cref="HealthStatus.Unhealthy"/>,
/// and never leaks a configured secret name.
/// </summary>
public sealed class ProviderReadinessHealthCheckTests
{
    private const string OwnerUserId = "owner-user";

    [Fact]
    public async Task CheckHealthAsync_reports_healthy_when_no_channel_is_configured_yet()
    {
        var repository = new InMemoryChannelRepository();
        var check = CreateCheck(repository, new ProviderReadinessService(
            new ProviderConfigurationService(repository), new FakeSecretResolver(), []));

        var result = await check.CheckHealthAsync(new HealthCheckContext());

        Assert.Equal(HealthStatus.Healthy, result.Status);
    }

    [Fact]
    public async Task CheckHealthAsync_reports_healthy_when_the_channel_has_no_critical_providers_configured()
    {
        var repository = new InMemoryChannelRepository();
        repository.Seed(DomainTestData.CreateChannel(OwnerUserId));
        var check = CreateCheck(repository, new ProviderReadinessService(
            new ProviderConfigurationService(repository), new FakeSecretResolver(), []));

        var result = await check.CheckHealthAsync(new HealthCheckContext());

        Assert.Equal(HealthStatus.Healthy, result.Status);
    }

    [Fact]
    public async Task CheckHealthAsync_reports_degraded_when_an_enabled_critical_provider_is_missing_its_secret()
    {
        var repository = new InMemoryChannelRepository();
        var channel = DomainTestData.CreateChannel(OwnerUserId);
        repository.Seed(channel);
        var configurationService = new ProviderConfigurationService(repository);
        var configuration = await configurationService.AddAsync(
            channel.Id, OwnerUserId, ProviderKind.LanguageModel, "openai", DomainTestData.At(1), CancellationToken.None);
        await configurationService.SetSecretReferenceAsync(
            channel.Id, OwnerUserId, configuration.Id, "apiKey", "openai-api-key", DomainTestData.At(2), CancellationToken.None);
        // Intentionally not configured on the fake secret resolver, so resolution fails.
        var check = CreateCheck(
            repository, new ProviderReadinessService(configurationService, new FakeSecretResolver(), []));

        var result = await check.CheckHealthAsync(new HealthCheckContext());

        Assert.Equal(HealthStatus.Degraded, result.Status);
        Assert.NotNull(result.Description);
        Assert.Contains("LanguageModel", result.Description, StringComparison.Ordinal);
        Assert.Contains("MissingConfiguration", result.Description, StringComparison.Ordinal);
        Assert.DoesNotContain("openai-api-key", result.Description, StringComparison.Ordinal);
    }

    [Fact]
    public async Task CheckHealthAsync_reports_healthy_when_every_configured_critical_provider_is_ready()
    {
        var repository = new InMemoryChannelRepository();
        var channel = DomainTestData.CreateChannel(OwnerUserId);
        repository.Seed(channel);
        var configurationService = new ProviderConfigurationService(repository);
        await configurationService.AddAsync(
            channel.Id, OwnerUserId, ProviderKind.LanguageModel, "openai", DomainTestData.At(1), CancellationToken.None);
        var probe = new FakeProviderConnectivityProbe(ProviderKind.LanguageModel);
        var check = CreateCheck(
            repository, new ProviderReadinessService(configurationService, new FakeSecretResolver(), [probe]));

        var result = await check.CheckHealthAsync(new HealthCheckContext());

        Assert.Equal(HealthStatus.Healthy, result.Status);
    }

    private static ProviderReadinessHealthCheck CreateCheck(
        InMemoryChannelRepository repository, ProviderReadinessService readiness) =>
        new(repository, readiness, NullLogger<ProviderReadinessHealthCheck>.Instance);
}
