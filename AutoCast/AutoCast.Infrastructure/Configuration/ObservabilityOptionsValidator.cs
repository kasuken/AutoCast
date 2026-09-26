using Microsoft.Extensions.Options;

namespace AutoCast.Infrastructure.Configuration;

internal sealed class ObservabilityOptionsValidator : IValidateOptions<ObservabilityOptions>
{
    public ValidateOptionsResult Validate(string? name, ObservabilityOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        if (string.IsNullOrWhiteSpace(options.OtlpEndpoint))
        {
            // No OTLP endpoint configured: telemetry falls back to the console exporter rather
            // than failing startup.
            return ValidateOptionsResult.Success;
        }

        if (!Uri.TryCreate(options.OtlpEndpoint, UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            return ValidateOptionsResult.Fail(
                $"Configuration '{ObservabilityOptions.OtlpEndpointConfigurationKey}' must be a valid HTTP or HTTPS URI when set.");
        }

        return ValidateOptionsResult.Success;
    }
}
