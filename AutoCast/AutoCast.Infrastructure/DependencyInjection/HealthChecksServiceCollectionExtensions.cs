using AutoCast.Infrastructure.HealthChecks;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace AutoCast.Infrastructure.DependencyInjection;

/// <summary>
/// Registers the liveness and dependency-readiness health checks exposed at
/// <c>/health/live</c> and <c>/health/ready</c> (TASK-OBS-04; see GitHub issue #136).
/// </summary>
/// <remarks>
/// The PostgreSQL readiness check is registered by
/// <see cref="InfrastructureServiceCollectionExtensions.AddAutoCastInfrastructure"/> itself,
/// alongside <see cref="Persistence.AutoCastDbContext"/>'s own registration, rather than here, to
/// avoid a second, duplicate <c>AddHealthChecks()</c> concern for the same dependency. Call this
/// method after both <see cref="InfrastructureServiceCollectionExtensions.AddAutoCastInfrastructure"/>
/// (which registers <see cref="AutoCast.Application.Providers.IProviderReadinessService"/> and
/// <see cref="AutoCast.Application.Abstractions.IChannelRepository"/>) and
/// <see cref="ServiceBusServiceCollectionExtensions.AddAutoCastWorkflowDispatch"/> (which registers
/// <see cref="Configuration.ServiceBusOptions"/> and, when configured, the Service Bus client), so
/// every dependency these checks resolve already exists in the container.
///
/// Every check tagged <c>"ready"</c> uses its own short, bounded timeout (see each check's
/// <c>Timeout</c> constant) so a hung or slow external dependency can never hang the
/// <c>/health/ready</c> response, and never includes a connection string, secret, or raw exception
/// in its <see cref="HealthCheckResult.Description"/>&#8212;only a fixed, safe status description.
/// The liveness check tagged <c>"live"</c> makes no external call at all, so it reflects only
/// whether the process itself is running.
/// </remarks>
public static class HealthChecksServiceCollectionExtensions
{
    /// <summary>The liveness tag applied to checks that make no external dependency call.</summary>
    public const string LiveTag = "live";

    /// <summary>The readiness tag applied to checks that gate <c>/health/ready</c>.</summary>
    public const string ReadyTag = "ready";

    /// <summary>
    /// Adds the liveness check (process is running, no dependency calls) and the workflow-dispatch
    /// and provider-readiness dependency checks.
    /// </summary>
    /// <param name="services">The service collection to extend.</param>
    /// <returns>The service collection for chaining.</returns>
    public static IServiceCollection AddAutoCastHealthChecks(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddHealthChecks()
            .AddCheck(
                "self",
                () => HealthCheckResult.Healthy("The application process is running."),
                tags: [LiveTag])
            .AddCheck<WorkflowDispatchHealthCheck>("workflow-dispatch", tags: [ReadyTag])
            .AddCheck<ProviderReadinessHealthCheck>("providers", tags: [ReadyTag]);

        return services;
    }
}
