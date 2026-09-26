using System.Net;
using AutoCast.Application.Channels;
using AutoCast.Application.Providers;
using AutoCast.Domain.Enums;
using AutoCast.Infrastructure.Persistence;
using AutoCast.Tests.Domain;
using AutoCast.Tests.Support;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace AutoCast.Tests.Infrastructure.HealthChecks;

/// <summary>
/// End-to-end coverage (TASK-OBS-04) of <c>/health/live</c> and <c>/health/ready</c> as mapped in
/// <c>AutoCast.Web/Program.cs</c>, against a real, migrated PostgreSQL database: the healthy
/// (fresh-install) state, and a configured-but-broken provider still reporting 200 rather than 503.
/// The unreachable-database 503 path is covered by
/// <see cref="HealthEndpointUnavailableDatabaseTests"/>, which needs neither Docker nor migrations.
/// </summary>
[Collection(PostgreSqlCollection.Name)]
public sealed class HealthEndpointIntegrationTests(PostgreSqlFixture postgres)
{
    [Fact]
    [Trait("Category", "Integration")]
    public async Task Health_endpoints_report_healthy_for_a_freshly_migrated_database_with_no_channel_configured()
    {
        await using var database = await postgres.CreateIsolatedDatabaseAsync();
        using var factory = await CreateMigratedFactoryAsync(database.ConnectionString);
        using var client = CreateClient(factory);

        var liveResponse = await client.GetAsync("/health/live");
        var readyResponse = await client.GetAsync("/health/ready");

        Assert.Equal(HttpStatusCode.OK, liveResponse.StatusCode);
        Assert.Equal(HttpStatusCode.OK, readyResponse.StatusCode);

        var liveBody = await liveResponse.Content.ReadAsStringAsync();
        var readyBody = await readyResponse.Content.ReadAsStringAsync();
        Assert.Contains("\"status\":\"Healthy\"", liveBody, StringComparison.Ordinal);
        Assert.Contains("\"status\":\"Healthy\"", readyBody, StringComparison.Ordinal);
        Assert.DoesNotContain(database.ConnectionString, readyBody, StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task Ready_endpoint_reports_200_when_an_enabled_provider_is_configured_but_missing_its_secret()
    {
        await using var database = await postgres.CreateIsolatedDatabaseAsync();
        using var factory = await CreateMigratedFactoryAsync(database.ConnectionString);

        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var context = scope.ServiceProvider.GetRequiredService<AutoCastDbContext>();
            var user = new TestIdentityUserBuilder().Build();
            context.Users.Add(user);
            await context.SaveChangesAsync();

            var channelService = scope.ServiceProvider.GetRequiredService<IChannelService>();
            var configurationService = scope.ServiceProvider.GetRequiredService<IProviderConfigurationService>();

            var channel = await channelService.CreateAsync(
                user.Id,
                DomainTestData.CreateProfileSettings(),
                DomainTestData.CreateStrategySettings(),
                DomainTestData.At(1),
                CancellationToken.None);
            var configuration = await configurationService.AddAsync(
                channel.Id, user.Id, ProviderKind.LanguageModel, "openai", DomainTestData.At(2), CancellationToken.None);
            await configurationService.SetSecretReferenceAsync(
                channel.Id, user.Id, configuration.Id, "apiKey", "openai-api-key", DomainTestData.At(3), CancellationToken.None);
            // No Key Vault is configured for this factory, so the secret reference cannot resolve
            // (NullSecretResolver): the provider is enabled but MissingConfiguration.
        }

        using var client = CreateClient(factory);
        var readyResponse = await client.GetAsync("/health/ready");
        var readyBody = await readyResponse.Content.ReadAsStringAsync();

        // A misconfigured, non-critical external provider must not flip the whole app unhealthy
        // (TASK-OBS-04): it is a noncritical outage (200/Degraded), never a restart-triggering 503.
        Assert.Equal(HttpStatusCode.OK, readyResponse.StatusCode);
        Assert.Contains("\"status\":\"Degraded\"", readyBody, StringComparison.Ordinal);
        Assert.Contains("LanguageModel", readyBody, StringComparison.Ordinal);
        Assert.DoesNotContain("openai-api-key", readyBody, StringComparison.Ordinal);
    }

    private static async Task<AutoCastWebApplicationFactory> CreateMigratedFactoryAsync(string connectionString)
    {
        var factory = new AutoCastWebApplicationFactory(connectionString);
        await using var scope = factory.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<AutoCastDbContext>();
        await context.Database.MigrateAsync();
        return factory;
    }

    private static HttpClient CreateClient(WebApplicationFactory<Program> factory) =>
        factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            BaseAddress = new Uri("https://localhost")
        });
}
