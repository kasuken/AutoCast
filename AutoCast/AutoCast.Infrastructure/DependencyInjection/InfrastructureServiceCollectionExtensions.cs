using AutoCast.Infrastructure.Configuration;
using AutoCast.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace AutoCast.Infrastructure.DependencyInjection;

/// <summary>
/// Registers infrastructure services used by application composition roots.
/// </summary>
public static class InfrastructureServiceCollectionExtensions
{
    /// <summary>
    /// Adds the PostgreSQL persistence and readiness-check services.
    /// </summary>
    /// <param name="services">The service collection to extend.</param>
    /// <param name="configuration">Application configuration containing the database connection string.</param>
    /// <returns>The service collection for chaining.</returns>
    public static IServiceCollection AddAutoCastInfrastructure(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services.AddSingleton<IValidateOptions<DatabaseOptions>>(new DatabaseOptionsValidator());
        services.AddOptions<DatabaseOptions>()
            .Configure(options =>
                options.ConnectionString = configuration.GetConnectionString(DatabaseOptions.ConnectionStringName))
            .ValidateOnStart();

        services.AddDbContext<AutoCastDbContext>((serviceProvider, options) =>
        {
            var databaseOptions = serviceProvider.GetRequiredService<IOptions<DatabaseOptions>>().Value;
            options.UseNpgsql(
                databaseOptions.ConnectionString,
                postgres => postgres.MigrationsAssembly(typeof(AutoCastDbContext).Assembly.GetName().Name));
        });

        services.AddHealthChecks()
            .AddDbContextCheck<AutoCastDbContext>("postgres", tags: ["ready"]);

        return services;
    }
}
