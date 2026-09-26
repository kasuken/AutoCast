using AutoCast.Infrastructure.Configuration;
using Azure.Messaging.ServiceBus;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace AutoCast.Infrastructure.HealthChecks;

/// <summary>
/// Readiness check (TASK-OBS-04) for the workflow-step dispatch transport chosen by
/// <see cref="AutoCast.Infrastructure.DependencyInjection.ServiceBusServiceCollectionExtensions.AddAutoCastWorkflowDispatch"/>.
/// </summary>
/// <remarks>
/// When Service Bus is not configured, the in-process fallback is a known, documented, non-durable
/// configuration (see docs/DEVELOPMENT.md "Workflow runtime")&#8212;not a failure&#8212;so this check
/// reports <see cref="HealthStatus.Healthy"/> in that case. When Service Bus <em>is</em> configured,
/// connectivity problems are treated as a noncritical, external outage: they are reported as
/// <see cref="HealthStatus.Degraded"/> (still a 200 response) rather than
/// <see cref="HealthStatus.Unhealthy"/>, so a transient Service Bus blip cannot, on its own, trigger
/// an App Service/orchestrator restart loop for a dependency Hangfire's persisted retry already
/// handles. Never surfaces the connection string, namespace, or the underlying exception.
/// </remarks>
public sealed class WorkflowDispatchHealthCheck(
    IOptions<ServiceBusOptions> serviceBusOptions,
    IEnumerable<ServiceBusClient> serviceBusClients,
    ILogger<WorkflowDispatchHealthCheck> logger) : IHealthCheck
{
    /// <summary>The maximum time this check waits for a Service Bus round trip before reporting degraded.</summary>
    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(3);

    private readonly IOptions<ServiceBusOptions> _serviceBusOptions =
        serviceBusOptions ?? throw new ArgumentNullException(nameof(serviceBusOptions));

    // Registered only when Service Bus is configured (see AddAutoCastWorkflowDispatch); resolving
    // it as IEnumerable<T> rather than requiring it lets this check run in every environment,
    // including local development and tests, without failing DI resolution.
    private readonly ServiceBusClient? _serviceBusClient = serviceBusClients?.FirstOrDefault();

    private readonly ILogger<WorkflowDispatchHealthCheck> _logger =
        logger ?? throw new ArgumentNullException(nameof(logger));

    /// <inheritdoc />
    public async Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context,
        CancellationToken cancellationToken = default)
    {
        var options = _serviceBusOptions.Value;
        if (!options.IsConfigured)
        {
            return HealthCheckResult.Healthy(
                "No Service Bus configured; using the in-process dispatch fallback (known non-durable, not a failure).");
        }

        if (_serviceBusClient is null)
        {
            // Defensive: should not happen when IsConfigured is true, since the same configuration
            // check gates ServiceBusClient registration in AddAutoCastWorkflowDispatch.
            return HealthCheckResult.Degraded("Service Bus is configured but its client could not be resolved.");
        }

        using var timeoutSource = new CancellationTokenSource(Timeout);
        using var linkedSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeoutSource.Token);

        try
        {
            await using var receiver = _serviceBusClient.CreateReceiver(options.QueueName);
            await receiver.PeekMessageAsync(cancellationToken: linkedSource.Token).ConfigureAwait(false);
            return HealthCheckResult.Healthy("Service Bus is configured and reachable.");
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            _logger.LogWarning("The Service Bus readiness probe did not complete within {Timeout}.", Timeout);
            return HealthCheckResult.Degraded("Service Bus did not respond within the allotted time.");
        }
        catch (Exception ex)
        {
            // The exception (which can include the namespace or a provider-specific error) is
            // logged for operators but never returned in the health check result.
            _logger.LogWarning(ex, "The Service Bus readiness probe failed.");
            return HealthCheckResult.Degraded("Service Bus is configured but not currently reachable.");
        }
    }
}
