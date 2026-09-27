using AutoCast.Application.Workflow.Diagnostics;
using AutoCast.Infrastructure.Workflow;
using Hangfire;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace AutoCast.Infrastructure.DependencyInjection;

/// <summary>
/// Registers the Production health monitor (TASK-OBS-05; GitHub issue #138): the detection/emission
/// services and a recurring Hangfire job that runs them on a schedule. Call
/// <see cref="AddAutoCastHangfire"/> first so <see cref="JobStorage"/> is configured before the
/// recurring job registrar hosted service runs.
/// </summary>
public static class ProductionHealthMonitoringServiceCollectionExtensions
{
    /// <summary>
    /// Adds <see cref="IProductionHealthDetector"/>, <see cref="IProductionHealthSignalEmitter"/>,
    /// <see cref="IProductionHealthMonitorJob"/>, and <see cref="IWorkflowBacklogProbe"/>, binds
    /// <see cref="ProductionHealthMonitorOptions"/> from configuration, and schedules
    /// <see cref="IProductionHealthMonitorJob.RunAsync"/> as a recurring Hangfire job on
    /// <see cref="ProductionHealthMonitorOptions.CronSchedule"/>.
    /// </summary>
    /// <param name="services">The service collection to extend.</param>
    /// <param name="configuration">The configuration root to bind <see cref="ProductionHealthMonitorOptions"/> from.</param>
    /// <returns>The service collection for chaining.</returns>
    public static IServiceCollection AddAutoCastProductionHealthMonitoring(
        this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services.AddOptions<ProductionHealthMonitorOptions>()
            .Configure(options => configuration.GetSection(ProductionHealthMonitorOptions.SectionName).Bind(options))
            .Validate(options => options.QueueBacklogThreshold >= 0, "QueueBacklogThreshold must not be negative.")
            .Validate(options => options.StuckRunningStepThreshold > TimeSpan.Zero, "StuckRunningStepThreshold must be positive.")
            .Validate(
                options => options.StuckWaitingForApprovalThreshold > TimeSpan.Zero,
                "StuckWaitingForApprovalThreshold must be positive.")
            .Validate(options => options.MissedCadenceGrace > TimeSpan.Zero, "MissedCadenceGrace must be positive.")
            .Validate(options => options.ReArmInterval > TimeSpan.Zero, "ReArmInterval must be positive.")
            .ValidateOnStart();

        // AutoCast.Application has no dependency on Microsoft.Extensions.Options (see e.g.
        // AzureOpenAiProviderSettings's own registration below for the same pattern), so the bound
        // IOptions<ProductionHealthMonitorOptions> is unwrapped once here into the plain instance
        // every Application-layer type in this feature takes directly.
        services.TryAddSingleton(serviceProvider =>
            serviceProvider.GetRequiredService<IOptions<ProductionHealthMonitorOptions>>().Value);

        services.AddSingleton<IWorkflowBacklogProbe, HangfireWorkflowBacklogProbe>();
        services.AddScoped<IProductionHealthDetector, ProductionHealthDetector>();
        // Singleton: ProductionHealthSignalEmitter's noise-safeguard (de-duplication/re-arm) state
        // must survive across detection cycles - see its own remarks.
        services.AddSingleton<IProductionHealthSignalEmitter, ProductionHealthSignalEmitter>();
        services.AddScoped<IProductionHealthMonitorJob, ProductionHealthMonitorJob>();
        services.TryAddSingleton(TimeProvider.System);

        services.AddHostedService<ProductionHealthMonitorRecurringJobRegistrar>();

        return services;
    }

    /// <summary>
    /// Registers <see cref="IProductionHealthMonitorJob.RunAsync"/> as a recurring Hangfire job on
    /// startup, once <see cref="JobStorage"/> (configured by <c>AddAutoCastHangfire</c>) is
    /// available. A dedicated hosted service, rather than an inline call in a composition root's
    /// <c>Program.cs</c>, keeps this scheduling self-contained in the same extension method that
    /// registers the job's own services.
    /// </summary>
    private sealed class ProductionHealthMonitorRecurringJobRegistrar(
        IRecurringJobManager recurringJobManager, IOptions<ProductionHealthMonitorOptions> options) : IHostedService
    {
        private const string RecurringJobId = "autocast-production-health-monitor";

        private readonly IRecurringJobManager _recurringJobManager =
            recurringJobManager ?? throw new ArgumentNullException(nameof(recurringJobManager));

        private readonly ProductionHealthMonitorOptions _options =
            (options ?? throw new ArgumentNullException(nameof(options))).Value;

        public Task StartAsync(CancellationToken cancellationToken)
        {
            _recurringJobManager.AddOrUpdate<IProductionHealthMonitorJob>(
                RecurringJobId,
                job => job.RunAsync(CancellationToken.None),
                _options.CronSchedule);
            return Task.CompletedTask;
        }

        public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    }
}
