using Microsoft.Extensions.Options;

namespace AutoCast.Infrastructure.Configuration;

internal sealed class ServiceBusOptionsValidator : IValidateOptions<ServiceBusOptions>
{
    public ValidateOptionsResult Validate(string? name, ServiceBusOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        if (string.IsNullOrWhiteSpace(options.QueueName))
        {
            return ValidateOptionsResult.Fail(
                $"Configuration '{ServiceBusOptions.QueueNameConfigurationKey}' cannot be blank.");
        }

        if (!options.IsConfigured)
        {
            // Service Bus is optional: no connection string or namespace means dispatch falls
            // back to the in-process transport rather than failing startup.
            return ValidateOptionsResult.Success;
        }

        if (!string.IsNullOrWhiteSpace(options.Namespace)
            && string.IsNullOrWhiteSpace(options.ConnectionString)
            && !options.Namespace.Contains('.', StringComparison.Ordinal))
        {
            return ValidateOptionsResult.Fail(
                $"Configuration '{ServiceBusOptions.NamespaceConfigurationKey}' must be a fully-qualified " +
                "namespace host name (e.g. 'my-namespace.servicebus.windows.net') when set without a connection string.");
        }

        return ValidateOptionsResult.Success;
    }
}
