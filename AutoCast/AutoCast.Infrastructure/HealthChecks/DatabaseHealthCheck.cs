using AutoCast.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Logging;

namespace AutoCast.Infrastructure.HealthChecks;

/// <summary>
/// Readiness check (TASK-OBS-04) for PostgreSQL connectivity, bounded by <see cref="Timeout"/> so a
/// hung or slow database can never hang the <c>/health/ready</c> endpoint or trigger an
/// orchestrator restart storm through an ever-growing backlog of stuck probes.
/// </summary>
/// <remarks>
/// Deliberately does not surface the connection string, server host, or the underlying exception:
/// only a fixed, secret-free description is ever returned, so the health endpoint response can be
/// exposed to unauthenticated infrastructure monitoring (see <c>Program.cs</c>) without leaking
/// deployment detail. The database is treated as a critical dependency: unlike the workflow-dispatch
/// and provider-readiness checks, a database outage reports <see cref="HealthStatus.Unhealthy"/>
/// (503) because the application genuinely cannot function without it.
/// </remarks>
public sealed class DatabaseHealthCheck(AutoCastDbContext dbContext, ILogger<DatabaseHealthCheck> logger) : IHealthCheck
{
    /// <summary>The maximum time this check waits for a database round trip before reporting unhealthy.</summary>
    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(3);

    private readonly AutoCastDbContext _dbContext = dbContext ?? throw new ArgumentNullException(nameof(dbContext));
    private readonly ILogger<DatabaseHealthCheck> _logger = logger ?? throw new ArgumentNullException(nameof(logger));

    /// <inheritdoc />
    public async Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context,
        CancellationToken cancellationToken = default)
    {
        using var timeoutSource = new CancellationTokenSource(Timeout);
        using var linkedSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeoutSource.Token);

        try
        {
            var canConnect = await _dbContext.Database.CanConnectAsync(linkedSource.Token).ConfigureAwait(false);
            return canConnect
                ? HealthCheckResult.Healthy("PostgreSQL is reachable.")
                : HealthCheckResult.Unhealthy("PostgreSQL is not reachable.");
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            _logger.LogWarning("The PostgreSQL readiness probe did not complete within {Timeout}.", Timeout);
            return HealthCheckResult.Unhealthy("PostgreSQL did not respond within the allotted time.");
        }
        catch (Exception ex)
        {
            // The exception (which can include the connection string, host, or a provider-specific
            // error) is logged for operators but never returned in the health check result.
            _logger.LogWarning(ex, "The PostgreSQL readiness probe failed.");
            return HealthCheckResult.Unhealthy("PostgreSQL is not reachable.");
        }
    }
}
