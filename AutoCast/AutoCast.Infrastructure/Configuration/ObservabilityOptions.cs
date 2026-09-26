namespace AutoCast.Infrastructure.Configuration;

/// <summary>
/// Configuration for OpenTelemetry trace, metric, and log export (TASK-OBS-01).
/// </summary>
/// <remarks>
/// The OTLP endpoint is optional: environments without one configured (e.g. local development or
/// tests) fall back to the OpenTelemetry console exporter, which prints signals to standard output
/// so telemetry can be observed without any cloud credentials or a running collector, mirroring how
/// <see cref="ServiceBusOptions"/> and <see cref="KeyVaultOptions"/> fall back to safe in-process
/// defaults when unconfigured. Enabling cloud export later is a configuration change only: set
/// <see cref="OtlpEndpointConfigurationKey"/> (e.g. to an OpenTelemetry Collector address) and no
/// code changes are required.
/// </remarks>
public sealed class ObservabilityOptions
{
    /// <summary>Gets the fully-qualified configuration key for the OTLP exporter endpoint.</summary>
    public const string OtlpEndpointConfigurationKey = "Observability:Otlp:Endpoint";

    /// <summary>
    /// Gets or sets the OTLP exporter endpoint (e.g. "http://localhost:4317" for a local
    /// OpenTelemetry Collector, or a cloud observability backend's OTLP ingestion URI). A
    /// <see langword="null"/> or empty value means traces, metrics, and logs are exported to the
    /// console instead.
    /// </summary>
    public string? OtlpEndpoint { get; set; }

    /// <summary>
    /// Gets whether an OTLP endpoint has been configured, i.e. whether telemetry should be
    /// exported to it instead of the console.
    /// </summary>
    public bool IsOtlpConfigured => !string.IsNullOrWhiteSpace(OtlpEndpoint);
}
