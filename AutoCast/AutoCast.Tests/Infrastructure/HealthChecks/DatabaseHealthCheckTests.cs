using AutoCast.Infrastructure.HealthChecks;
using AutoCast.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Logging.Abstractions;

namespace AutoCast.Tests.Infrastructure.HealthChecks;

/// <summary>
/// Covers TASK-OBS-04's "unavailable dependency" acceptance criterion for
/// <see cref="DatabaseHealthCheck"/>: an unreachable database is reported
/// <see cref="HealthStatus.Unhealthy"/>, quickly (bounded by <see cref="DatabaseHealthCheck.Timeout"/>),
/// and without the connection string or host ever appearing in the result. The "database
/// reachable" path is covered by <see cref="DatabaseHealthCheckIntegrationTests"/>, which needs a
/// real PostgreSQL instance; this class needs neither Docker nor network access.
/// </summary>
public sealed class DatabaseHealthCheckTests
{
    [Fact]
    public async Task CheckHealthAsync_reports_unhealthy_when_the_database_is_unreachable_without_leaking_the_connection_string()
    {
        const string connectionString =
            "Host=127.0.0.1;Port=1;Database=autocast;Username=autocast;Password=super-secret-password;Timeout=1";
        var contextOptions = new DbContextOptionsBuilder<AutoCastDbContext>().UseNpgsql(connectionString).Options;
        await using var dbContext = new AutoCastDbContext(contextOptions);
        var check = new DatabaseHealthCheck(dbContext, NullLogger<DatabaseHealthCheck>.Instance);

        var result = await check.CheckHealthAsync(new HealthCheckContext());

        Assert.Equal(HealthStatus.Unhealthy, result.Status);
        Assert.NotNull(result.Description);
        Assert.DoesNotContain("super-secret-password", result.Description, StringComparison.Ordinal);
        Assert.DoesNotContain("127.0.0.1", result.Description, StringComparison.Ordinal);
        Assert.Null(result.Exception);
    }
}
