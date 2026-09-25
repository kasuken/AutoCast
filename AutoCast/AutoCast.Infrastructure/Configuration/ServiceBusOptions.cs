namespace AutoCast.Infrastructure.Configuration;

/// <summary>
/// Configuration for the Azure Service Bus queue used to dispatch workflow-step execution
/// requests to the out-of-process worker.
/// </summary>
/// <remarks>
/// Service Bus is optional: environments without a configured namespace or connection string
/// (e.g. local development, tests, or this dev/CI environment where no live Service Bus
/// credentials exist) fall back to
/// <see cref="AutoCast.Infrastructure.Workflow.InProcessWorkflowStepDispatcher"/> and its matching
/// in-process processor so that the workflow runtime still functions end-to-end without Azure
/// credentials, mirroring how <see cref="KeyVaultOptions"/> falls back to
/// <see cref="AutoCast.Infrastructure.Providers.NullSecretResolver"/>.
/// </remarks>
public sealed class ServiceBusOptions
{
    /// <summary>Gets the fully-qualified configuration key for the Service Bus connection string.</summary>
    public const string ConnectionStringConfigurationKey = "ServiceBus:ConnectionString";

    /// <summary>Gets the fully-qualified configuration key for the fully-qualified Service Bus namespace.</summary>
    public const string NamespaceConfigurationKey = "ServiceBus:Namespace";

    /// <summary>Gets the fully-qualified configuration key for the dispatch queue name.</summary>
    public const string QueueNameConfigurationKey = "ServiceBus:QueueName";

    /// <summary>The default dispatch queue name used when none is configured.</summary>
    public const string DefaultQueueName = "workflow-step-dispatch";

    /// <summary>
    /// Gets or sets the Service Bus connection string (e.g. from a shared access policy). When
    /// set, this takes precedence over <see cref="Namespace"/> for authentication. A
    /// <see langword="null"/> or empty value combined with an empty <see cref="Namespace"/> means
    /// Service Bus is not configured for this environment.
    /// </summary>
    public string? ConnectionString { get; set; }

    /// <summary>
    /// Gets or sets the fully-qualified Service Bus namespace (e.g. "my-namespace.servicebus.windows.net")
    /// used to authenticate with <see cref="Azure.Identity.DefaultAzureCredential"/> when no
    /// <see cref="ConnectionString"/> is configured (managed identity in hosted environments, per NFR-SEC-01).
    /// </summary>
    public string? Namespace { get; set; }

    /// <summary>
    /// Gets or sets the name of the queue used for workflow-step dispatch messages.
    /// </summary>
    public string QueueName { get; set; } = DefaultQueueName;

    /// <summary>
    /// Gets whether either a connection string or a namespace has been configured, i.e. whether
    /// the real Azure Service Bus dispatcher should be used instead of the in-process fallback.
    /// </summary>
    public bool IsConfigured =>
        !string.IsNullOrWhiteSpace(ConnectionString) || !string.IsNullOrWhiteSpace(Namespace);
}
