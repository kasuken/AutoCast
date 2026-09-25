using AutoCast.Infrastructure.Configuration;
using Hangfire;
using Hangfire.PostgreSql;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace AutoCast.Infrastructure.DependencyInjection;

/// <summary>
/// Registers Hangfire (job storage, server, and dashboard support) for the durable workflow
/// scheduler described in EPIC-WF (see docs/DEVELOPMENT.md "Workflow runtime" and GitHub issue #28).
/// </summary>
/// <remarks>
/// Hangfire uses the same PostgreSQL database as the rest of the application: the connection
/// string is read from the already-registered <see cref="DatabaseOptions"/> so no second
/// connection string needs to be configured. This is a separate extension method from
/// <see cref="InfrastructureServiceCollectionExtensions.AddAutoCastInfrastructure"/> so that
/// composition roots which do not need a job scheduler (or tests exercising options validation
/// in isolation) are unaffected.
/// </remarks>
public static class HangfireServiceCollectionExtensions
{
    /// <summary>
    /// Adds Hangfire job storage (backed by PostgreSQL) and a background job server that
    /// processes enqueued jobs. Call <c>AddAutoCastInfrastructure</c> first so that
    /// <see cref="DatabaseOptions"/> is registered.
    /// </summary>
    /// <param name="services">The service collection to extend.</param>
    /// <returns>The service collection for chaining.</returns>
    public static IServiceCollection AddAutoCastHangfire(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddHangfire((serviceProvider, configuration) =>
        {
            var databaseOptions = serviceProvider.GetRequiredService<IOptions<DatabaseOptions>>().Value;
            configuration
                .SetDataCompatibilityLevel(CompatibilityLevel.Version_180)
                .UseSimpleAssemblyNameTypeSerializer()
                .UseRecommendedSerializerSettings()
                .UsePostgreSqlStorage(storage => storage.UseNpgsqlConnection(databaseOptions.ConnectionString));
        });

        services.AddHangfireServer();

        return services;
    }
}
