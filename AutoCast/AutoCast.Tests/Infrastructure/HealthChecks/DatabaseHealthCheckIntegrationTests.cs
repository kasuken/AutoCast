using AutoCast.Infrastructure.HealthChecks;
using AutoCast.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Logging.Abstractions;

namespace AutoCast.Tests.Infrastructure.HealthChecks;

/// <summary>
/// Covers TASK-OBS-04's "healthy dependency" path for <see cref="DatabaseHealthCheck"/> against a
/// real, reachable PostgreSQL instance. The unreachable-database path is covered by
/// <see cref="DatabaseHealthCheckTests"/>, which needs neither Docker nor a real database.
/// </summary>
[Collection(PostgreSqlCollection.Name)]
public sealed class DatabaseHealthCheckIntegrationTests(PostgreSqlFixture postgres)
{
    [Fact]
    [Trait("Category", "Integration")]
    public async Task CheckHealthAsync_reports_healthy_when_the_database_is_reachable()
    {
        await using var database = await postgres.CreateIsolatedDatabaseAsync();
        var contextOptions = new DbContextOptionsBuilder<AutoCastDbContext>().UseNpgsql(database.ConnectionString).Options;
        await using var dbContext = new AutoCastDbContext(contextOptions);
        var check = new DatabaseHealthCheck(dbContext, NullLogger<DatabaseHealthCheck>.Instance);

        var result = await check.CheckHealthAsync(new HealthCheckContext());

        Assert.Equal(HealthStatus.Healthy, result.Status);
    }
}
