using System.Diagnostics;
using System.Diagnostics.Metrics;
using AutoCast.Infrastructure.Configuration;
using AutoCast.Infrastructure.DependencyInjection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using OpenTelemetry.Metrics;
using OpenTelemetry.Trace;

namespace AutoCast.Tests.Infrastructure;

/// <summary>
/// Covers TASK-OBS-01: <see cref="ObservabilityServiceCollectionExtensions.AddAutoCastObservability"/>
/// registers a working OpenTelemetry pipeline without throwing, falls back to local (console)
/// export when no OTLP endpoint is configured, and can be pointed at an OTLP collector by
/// configuration alone. These tests need no database or Docker, so they run under the fast
/// "Category!=Integration" filter alongside <see cref="DatabaseOptionsValidationTests"/> and
/// <see cref="ServiceBusOptionsValidationTests"/>.
/// </summary>
public sealed class ObservabilityServiceCollectionExtensionsTests
{
    private const string ServiceName = "AutoCast.Tests";

    [Fact]
    public void Registration_without_an_otlp_endpoint_emits_a_span_and_a_metric_locally()
    {
        var configuration = new ConfigurationBuilder().Build();
        var services = new ServiceCollection();
        services.AddAutoCastObservability(configuration, ServiceName);

        // Attach an in-memory exporter alongside the production registration (a second
        // AddOpenTelemetry()/WithTracing()/WithMetrics() call merges into the same provider
        // instead of creating a second one) so the test can observe what was actually exported,
        // without requiring a console, collector, or Docker.
        var exportedActivities = new List<Activity>();
        var exportedMetrics = new List<Metric>();
        services.AddOpenTelemetry()
            .WithTracing(tracing => tracing.AddInMemoryExporter(exportedActivities))
            .WithMetrics(metrics => metrics.AddInMemoryExporter(exportedMetrics));

        using var provider = services.BuildServiceProvider();

        // Resolving the providers subscribes their ActivityListener/MeterListener, which must
        // happen before any activity/measurement is recorded below or nothing is captured.
        var tracerProvider = provider.GetRequiredService<TracerProvider>();
        var meterProvider = provider.GetRequiredService<MeterProvider>();

        using var activitySource = new ActivitySource(ServiceName);
        using (var activity = activitySource.StartActivity("smoke-test-span"))
        {
            activity?.SetTag("smoke.test", true);
        }

        using var meter = new Meter(ServiceName);
        meter.CreateCounter<long>("smoke.test.counter").Add(1);

        tracerProvider.ForceFlush();
        meterProvider.ForceFlush();

        Assert.Contains(exportedActivities, exported => exported.DisplayName == "smoke-test-span");
        Assert.Contains(exportedMetrics, exported => exported.Name == "smoke.test.counter");
    }

    [Fact]
    public void Registration_without_an_otlp_endpoint_leaves_observability_unconfigured_for_cloud_export()
    {
        var configuration = new ConfigurationBuilder().Build();
        var services = new ServiceCollection();
        services.AddAutoCastObservability(configuration, ServiceName);

        using var provider = services.BuildServiceProvider();

        var options = provider.GetRequiredService<IOptions<ObservabilityOptions>>().Value;

        Assert.False(options.IsOtlpConfigured);
    }

    [Fact]
    public void Registration_with_a_configured_otlp_endpoint_binds_it_for_cloud_export()
    {
        const string endpoint = "http://localhost:4317";
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                [ObservabilityOptions.OtlpEndpointConfigurationKey] = endpoint
            })
            .Build();
        var services = new ServiceCollection();
        services.AddAutoCastObservability(configuration, ServiceName);

        using var provider = services.BuildServiceProvider();

        var options = provider.GetRequiredService<IOptions<ObservabilityOptions>>().Value;

        Assert.True(options.IsOtlpConfigured);
        Assert.Equal(endpoint, options.OtlpEndpoint);
    }

    [Fact]
    public void Malformed_otlp_endpoint_fails_validation_with_an_actionable_message()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                [ObservabilityOptions.OtlpEndpointConfigurationKey] = "not-a-uri"
            })
            .Build();
        var services = new ServiceCollection();
        services.AddAutoCastObservability(configuration, ServiceName);

        using var provider = services.BuildServiceProvider();

        var exception = Assert.Throws<OptionsValidationException>(
            () => provider.GetRequiredService<IOptions<ObservabilityOptions>>().Value);

        Assert.Contains(ObservabilityOptions.OtlpEndpointConfigurationKey, exception.Message, StringComparison.Ordinal);
    }
}
