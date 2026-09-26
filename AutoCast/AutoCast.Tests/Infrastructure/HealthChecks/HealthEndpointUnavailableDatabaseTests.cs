using System.Net;
using AutoCast.Infrastructure.Configuration;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;

namespace AutoCast.Tests.Infrastructure.HealthChecks;

/// <summary>
/// Covers TASK-OBS-04's "unavailable dependency" acceptance criterion end-to-end: with a
/// syntactically valid but unreachable database connection string, <c>/health/live</c> still
/// reports 200 (it makes no dependency call), while <c>/health/ready</c> reports 503 without ever
/// including the connection string, host, or password in its response body. Needs neither Docker
/// nor network access; the healthy-database path is covered by
/// <see cref="HealthEndpointIntegrationTests"/>.
/// </summary>
public sealed class HealthEndpointUnavailableDatabaseTests
{
    private const string ConnectionString =
        "Host=127.0.0.1;Port=1;Database=autocast;Username=autocast;Password=super-secret-password;Timeout=1";

    [Fact]
    public async Task Live_endpoint_stays_healthy_while_ready_endpoint_reports_503_for_an_unreachable_database()
    {
        using var factory = new NoHostedServicesWebApplicationFactory(ConnectionString);
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            BaseAddress = new Uri("https://localhost")
        });

        var liveResponse = await client.GetAsync("/health/live");
        var readyResponse = await client.GetAsync("/health/ready");

        Assert.Equal(HttpStatusCode.OK, liveResponse.StatusCode);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, readyResponse.StatusCode);

        var readyBody = await readyResponse.Content.ReadAsStringAsync();
        Assert.Contains("\"status\":\"Unhealthy\"", readyBody, StringComparison.Ordinal);
        Assert.DoesNotContain("super-secret-password", readyBody, StringComparison.Ordinal);
        Assert.DoesNotContain("127.0.0.1", readyBody, StringComparison.Ordinal);
        Assert.DoesNotContain(ConnectionString, readyBody, StringComparison.Ordinal);
    }

    /// <summary>
    /// A dedicated factory (rather than the shared <c>AutoCastWebApplicationFactory</c>) for this
    /// one deliberately-unreachable-database scenario: it also removes every registered
    /// <see cref="IHostedService"/> (Hangfire's background server, the in-process workflow
    /// dispatch processor, etc.), none of which the endpoints under test depend on, so that a
    /// background service's own attempt to reach the same unreachable database cannot block
    /// application shutdown/disposal for the Hangfire storage's connection/retry timeouts.
    /// </summary>
    private sealed class NoHostedServicesWebApplicationFactory(string connectionString) : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Testing");
            builder.ConfigureAppConfiguration((_, configuration) =>
            {
                configuration.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    [DatabaseOptions.ConnectionStringConfigurationKey] = connectionString
                });
            });
            builder.ConfigureServices(services => services.RemoveAll<IHostedService>());
        }
    }
}
