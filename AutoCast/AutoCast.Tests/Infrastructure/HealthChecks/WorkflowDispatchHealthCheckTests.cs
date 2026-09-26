using AutoCast.Infrastructure.Configuration;
using AutoCast.Infrastructure.HealthChecks;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace AutoCast.Tests.Infrastructure.HealthChecks;

/// <summary>
/// Covers TASK-OBS-04's requirement that the unconfigured, non-durable in-process dispatch
/// fallback (docs/DEVELOPMENT.md "Workflow runtime") is never itself reported as a failure, and
/// that a configuration inconsistency is surfaced as <see cref="HealthStatus.Degraded"/> (a
/// noncritical outage per TASK-OBS-04's acceptance criteria) rather than
/// <see cref="HealthStatus.Unhealthy"/>. Deliberately does not exercise real Service Bus
/// connectivity, which would require live Azure credentials or network access this suite avoids.
/// </summary>
public sealed class WorkflowDispatchHealthCheckTests
{
    [Fact]
    public async Task CheckHealthAsync_reports_healthy_when_service_bus_is_not_configured()
    {
        var check = new WorkflowDispatchHealthCheck(
            Options.Create(new ServiceBusOptions()),
            [],
            NullLogger<WorkflowDispatchHealthCheck>.Instance);

        var result = await check.CheckHealthAsync(new HealthCheckContext());

        Assert.Equal(HealthStatus.Healthy, result.Status);
        Assert.NotNull(result.Description);
        Assert.Contains("in-process", result.Description, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task CheckHealthAsync_reports_degraded_when_service_bus_is_configured_but_no_client_was_registered()
    {
        // Defensive path: AddAutoCastWorkflowDispatch always registers a ServiceBusClient whenever
        // ServiceBusOptions.IsConfigured is true, so this models an inconsistency that should never
        // itself restart the app.
        var check = new WorkflowDispatchHealthCheck(
            Options.Create(new ServiceBusOptions { Namespace = "my-namespace.servicebus.windows.net" }),
            [],
            NullLogger<WorkflowDispatchHealthCheck>.Instance);

        var result = await check.CheckHealthAsync(new HealthCheckContext());

        Assert.Equal(HealthStatus.Degraded, result.Status);
        Assert.NotNull(result.Description);
        Assert.DoesNotContain("my-namespace", result.Description, StringComparison.Ordinal);
    }
}
