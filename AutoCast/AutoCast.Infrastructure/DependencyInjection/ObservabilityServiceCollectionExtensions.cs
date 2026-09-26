using System.Reflection;
using AutoCast.Application.Workflow.Diagnostics;
using AutoCast.Infrastructure.Configuration;
using AutoCast.Providers.Common;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using OpenTelemetry.Logs;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;

namespace AutoCast.Infrastructure.DependencyInjection;

/// <summary>
/// Registers OpenTelemetry traces, metrics, and structured logging for an AutoCast host
/// (TASK-OBS-01; see docs/DEVELOPMENT.md "Observability" and GitHub issue #137).
/// </summary>
/// <remarks>
/// Shared by both composition roots (<c>AutoCast.Web</c> and <c>AutoCast.Workers</c>) so the two
/// hosts observe the same signals the same way: ASP.NET Core and outbound HTTP instrumentation for
/// traces and metrics, .NET runtime metrics (GC, thread pool, exceptions), Npgsql tracing/metrics
/// for database calls, and the application's own <c>ILogger</c> output attached to the OpenTelemetry
/// logging pipeline. Mirrors the optional-dependency fallback pattern used by
/// <see cref="ServiceBusServiceCollectionExtensions.AddAutoCastWorkflowDispatch"/> and
/// <see cref="InfrastructureServiceCollectionExtensions.AddAutoCastInfrastructure"/>: when
/// <see cref="ObservabilityOptions.OtlpEndpointConfigurationKey"/> is configured, signals are
/// exported via OTLP to that collector/backend; otherwise they are written to the console, so
/// telemetry can always be observed locally without cloud credentials or a running collector.
/// Enabling cloud export later is a configuration change only.
///
/// Deliberately does not enable HTTP request/response body capture (neither the ASP.NET Core nor
/// the HTTP client instrumentation libraries capture bodies by default, and no <c>Enrich*</c>
/// callback is registered here that would read them), so generated media payloads and provider
/// request/response bodies are never captured. No secret, connection string, or Authorization
/// header value is added to telemetry: instrumentation only records route templates, status codes,
/// and durations, never header or body content.
/// </remarks>
public static class ObservabilityServiceCollectionExtensions
{
    /// <summary>Gets the shared resource namespace applied to every AutoCast host's telemetry.</summary>
    public const string ServiceNamespace = "AutoCast";

    /// <summary>
    /// Adds OpenTelemetry tracing, metrics, and logging for <paramref name="serviceName"/> (e.g.
    /// <c>"AutoCast.Web"</c> or <c>"AutoCast.Workers"</c>), exporting to the OTLP endpoint
    /// configured at <see cref="ObservabilityOptions.OtlpEndpointConfigurationKey"/> when set, or
    /// to the console otherwise.
    /// </summary>
    /// <param name="services">The service collection to extend.</param>
    /// <param name="configuration">Application configuration containing the optional OTLP endpoint.</param>
    /// <param name="serviceName">
    /// The OpenTelemetry <c>service.name</c> resource attribute identifying this host.
    /// </param>
    /// <returns>The service collection for chaining.</returns>
    public static IServiceCollection AddAutoCastObservability(
        this IServiceCollection services,
        IConfiguration configuration,
        string serviceName)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentException.ThrowIfNullOrWhiteSpace(serviceName);

        services.AddSingleton<IValidateOptions<ObservabilityOptions>>(new ObservabilityOptionsValidator());
        services.AddOptions<ObservabilityOptions>()
            .Configure(options =>
                options.OtlpEndpoint = configuration[ObservabilityOptions.OtlpEndpointConfigurationKey])
            .ValidateOnStart();

        // Read directly (rather than resolving IOptions<T>) because exporter registration below
        // happens at service-registration time, before the service provider exists.
        var otlpEndpoint = configuration[ObservabilityOptions.OtlpEndpointConfigurationKey];
        var isOtlpConfigured = !string.IsNullOrWhiteSpace(otlpEndpoint);
        var serviceVersion = Assembly.GetEntryAssembly()?.GetName().Version?.ToString() ?? "0.0.0";

        services.AddOpenTelemetry()
            .ConfigureResource(resource => resource
                .AddService(serviceName, serviceNamespace: ServiceNamespace, serviceVersion: serviceVersion))
            .WithTracing(tracing =>
            {
                tracing
                    .AddSource(serviceName)
                    // Workflow-step correlation activities (TASK-OBS-02): dispatch, transport
                    // hand-off, Hangfire-driven retry, and stage-effect execution all emit under
                    // this shared source so a single trace can follow one attempt end-to-end.
                    .AddSource(WorkflowTelemetry.ActivitySourceName)
                    .AddAspNetCoreInstrumentation()
                    .AddHttpClientInstrumentation();

                // Called as an explicit static method (rather than extension-method syntax) to
                // avoid the compiler resolving the "AddNpgsql" name to
                // Microsoft.Extensions.DependencyInjection.NpgsqlServiceCollectionExtensions'
                // unrelated EF Core AddNpgsql&lt;TContext&gt;(IServiceCollection, ...) overload,
                // which shadows Npgsql.TracerProviderBuilderExtensions.AddNpgsql once both
                // namespaces are reachable from this file.
                Npgsql.TracerProviderBuilderExtensions.AddNpgsql(tracing);

                if (isOtlpConfigured)
                {
                    tracing.AddOtlpExporter(otlp => otlp.Endpoint = new Uri(otlpEndpoint!));
                }
                else
                {
                    tracing.AddConsoleExporter();
                }
            })
            .WithMetrics(metrics =>
            {
                metrics
                    .AddMeter(serviceName)
                    // Workflow-step stage-effect, queue-delay, duration, and retry/failure-rate
                    // metrics (TASK-OBS-02, TASK-OBS-03).
                    .AddMeter(WorkflowTelemetry.MeterName)
                    // Outbound provider-call latency, recorded at the ProviderCallExecutor seam so
                    // any concrete provider adapter is measured without further registration
                    // (TASK-OBS-03).
                    .AddMeter(ProviderTelemetry.MeterName)
                    .AddAspNetCoreInstrumentation()
                    .AddHttpClientInstrumentation()
                    .AddRuntimeInstrumentation();

                // Explicit static call for the same shadowing reason as AddNpgsql above.
                Npgsql.MeterProviderBuilderExtensions.AddNpgsqlInstrumentation(metrics, _ => { });

                if (isOtlpConfigured)
                {
                    metrics.AddOtlpExporter(otlp => otlp.Endpoint = new Uri(otlpEndpoint!));
                }
                else
                {
                    metrics.AddConsoleExporter();
                }
            });

        services.AddLogging(logging => logging.AddOpenTelemetry(otel =>
        {
            // IncludeFormattedMessage/IncludeScopes surface the same structured log content already
            // flowing through ILogger; ParseStateValues is left at its default (off) and no
            // Enrich/Filter callback is added, so nothing beyond that structured log content
            // (never raw exception dumps, provider payloads, or secrets, per logging conventions
            // elsewhere in the codebase) reaches the exporter.
            otel.IncludeFormattedMessage = true;
            otel.IncludeScopes = true;

            if (isOtlpConfigured)
            {
                otel.AddOtlpExporter(otlp => otlp.Endpoint = new Uri(otlpEndpoint!));
            }
            else
            {
                otel.AddConsoleExporter();
            }
        }));

        return services;
    }
}
