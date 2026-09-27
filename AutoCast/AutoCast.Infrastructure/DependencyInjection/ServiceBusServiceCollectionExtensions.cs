using Azure.Identity;
using Azure.Messaging.ServiceBus;
using AutoCast.Application.Workflow;
using AutoCast.Infrastructure.Configuration;
using AutoCast.Infrastructure.Workflow;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace AutoCast.Infrastructure.DependencyInjection;

/// <summary>
/// Registers the workflow-step dispatch transport and retry-scheduling seam described in EPIC-WF
/// (see docs/DEVELOPMENT.md "Workflow runtime" and GitHub issue #28, DISC-08).
/// </summary>
/// <remarks>
/// Mirrors the Key Vault secret-resolver pattern in
/// <see cref="InfrastructureServiceCollectionExtensions.AddAutoCastInfrastructure"/>: when a
/// Service Bus connection string or namespace is configured, the real Azure Service Bus
/// dispatcher and processor are registered; otherwise an in-process, in-memory fallback is
/// registered so the workflow runtime still functions end-to-end without live Azure credentials
/// (local development, CI, and this repository's test suite). Unlike the secret-resolver factory
/// (which can defer its choice to first resolution), the dispatch processor is a hosted service
/// registered by concrete type, so the choice between the real and fallback transport is made
/// here at registration time by reading configuration directly, using the same configuration keys
/// that <see cref="ServiceBusOptions"/> itself binds from.
/// </remarks>
public static class ServiceBusServiceCollectionExtensions
{
    /// <summary>
    /// Adds the workflow-step dispatcher and its matching background processor, choosing between
    /// a real Azure Service Bus transport and an in-process fallback based on whether Service Bus
    /// is configured, along with the Hangfire-backed retry scheduler (<see cref="WorkflowRetryPolicy"/>,
    /// <see cref="IWorkflowRetryScheduler"/>, <see cref="IWorkflowRetryProcessor"/>) used to
    /// durably back off and redispatch retryable failed attempts (TASK-WF-05). Call
    /// <c>AddAutoCastHangfire</c> as well so <see cref="Hangfire.IBackgroundJobClient"/> is
    /// registered for the retry scheduler to resolve.
    /// </summary>
    /// <param name="services">The service collection to extend.</param>
    /// <param name="configuration">Application configuration containing the optional Service Bus settings.</param>
    /// <returns>The service collection for chaining.</returns>
    public static IServiceCollection AddAutoCastWorkflowDispatch(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services.TryAddSingleton(TimeProvider.System);

        // Scoped, not singleton (TASK-CONTENT-02): WorkflowStepHandlerDispatchEffect routes to
        // IWorkflowStepHandler implementations (ResearchTopicJob, GenerateScriptJob,
        // ReviewScriptJob, ...) that depend on the scoped IWorkflowExecutionRepository/
        // IChannelRepository, for the same reason IWorkflowStepExecutor below is scoped. It
        // replaces PlaceholderWorkflowStageEffect as the registered IWorkflowStageEffect but keeps
        // an identical no-op fallback for any step key without a registered handler yet, so a
        // pipeline stage this epic does not implement (e.g. rendering) is unaffected.
        services.TryAddScoped<IWorkflowStageEffect, WorkflowStepHandlerDispatchEffect>();
        services.TryAddSingleton(new WorkflowRetryPolicy());
        services.TryAddSingleton<IWorkflowRetryScheduler, HangfireWorkflowRetryScheduler>();

        // Singleton: the same in-process registry instance must be shared by the web request that
        // calls IWorkflowCancellationService and whichever scope is executing the step's stage
        // effect, so a cancellation signal actually reaches the running effect (TASK-WF-06).
        services.TryAddSingleton<IWorkflowExecutionCancellationRegistry, InProcessWorkflowExecutionCancellationRegistry>();

        // Scoped, not singleton: depends on the scoped IWorkflowExecutionRepository (see the note
        // on IWorkflowStepExecutor below).
        services.TryAddScoped<IWorkflowCancellationService, WorkflowCancellationService>();

        // Scoped, not singleton: depends on the scoped IWorkflowExecutionRepository and
        // IChannelRepository (TASK-WF-07/TASK-WF-08).
        services.TryAddScoped<IWorkflowStepRetryCommand, WorkflowStepRetryCommand>();
        services.TryAddScoped<IApprovalGateService, ApprovalGateService>();

        // Scoped, not singleton: WorkflowStepExecutor depends on IWorkflowExecutionRepository,
        // which wraps the scoped, per-request AutoCastDbContext. The dispatch processors below are
        // singleton hosted services, so each resolves this executor from a fresh IServiceScope
        // created per received message rather than injecting it directly (a captive-dependency
        // violation). IWorkflowRetryProcessor has the same dependency shape and is likewise
        // scoped; Hangfire.AspNetCore creates its own DI scope per job invocation, so no manual
        // scope-creation workaround is needed for it.
        services.TryAddScoped<IWorkflowStepExecutor, WorkflowStepExecutor>();
        services.TryAddScoped<IWorkflowRetryProcessor, WorkflowRetryProcessor>();

        services.AddSingleton<IValidateOptions<ServiceBusOptions>>(new ServiceBusOptionsValidator());
        services.AddOptions<ServiceBusOptions>()
            .Configure(options =>
            {
                options.ConnectionString = configuration[ServiceBusOptions.ConnectionStringConfigurationKey];
                options.Namespace = configuration[ServiceBusOptions.NamespaceConfigurationKey];
                options.QueueName =
                    configuration[ServiceBusOptions.QueueNameConfigurationKey] ?? ServiceBusOptions.DefaultQueueName;
            })
            .ValidateOnStart();

        var connectionString = configuration[ServiceBusOptions.ConnectionStringConfigurationKey];
        var serviceBusNamespace = configuration[ServiceBusOptions.NamespaceConfigurationKey];
        var isServiceBusConfigured =
            !string.IsNullOrWhiteSpace(connectionString) || !string.IsNullOrWhiteSpace(serviceBusNamespace);

        if (isServiceBusConfigured)
        {
            services.AddSingleton(serviceProvider =>
            {
                var options = serviceProvider.GetRequiredService<IOptions<ServiceBusOptions>>().Value;
                return !string.IsNullOrWhiteSpace(options.ConnectionString)
                    ? new ServiceBusClient(options.ConnectionString)
                    : new ServiceBusClient(options.Namespace, new DefaultAzureCredential());
            });
            services.AddSingleton<IWorkflowStepDispatcher, ServiceBusWorkflowStepDispatcher>();
            services.AddHostedService<ServiceBusWorkflowStepDispatchProcessor>();
        }
        else
        {
            services.AddSingleton<InProcessWorkflowStepDispatchQueue>();
            services.AddSingleton<IWorkflowStepDispatcher, InProcessWorkflowStepDispatcher>();
            services.AddHostedService<InProcessWorkflowStepDispatchProcessor>();
        }

        return services;
    }
}
