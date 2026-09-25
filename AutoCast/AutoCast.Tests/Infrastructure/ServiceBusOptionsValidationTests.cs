using AutoCast.Application.Workflow;
using AutoCast.Infrastructure.Configuration;
using AutoCast.Infrastructure.DependencyInjection;
using AutoCast.Infrastructure.Workflow;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace AutoCast.Tests.Infrastructure;

public sealed class ServiceBusOptionsValidationTests
{
    [Fact]
    public void Missing_configuration_is_valid_and_falls_back_to_in_process_dispatch()
    {
        using var services = CreateServices(connectionString: null, ns: null, queueName: null);

        var options = services.GetRequiredService<IOptions<ServiceBusOptions>>().Value;

        Assert.False(options.IsConfigured);
        Assert.Equal(ServiceBusOptions.DefaultQueueName, options.QueueName);
    }

    [Fact]
    public void A_blank_queue_name_fails_validation()
    {
        using var services = CreateServices(connectionString: null, ns: null, queueName: "   ");

        Assert.Throws<OptionsValidationException>(
            () => services.GetRequiredService<IOptions<ServiceBusOptions>>().Value);
    }

    [Fact]
    public void A_connection_string_alone_is_valid_and_marks_the_options_as_configured()
    {
        using var services = CreateServices(
            connectionString: "Endpoint=sb://fake.servicebus.windows.net/;SharedAccessKeyName=fake;SharedAccessKey=fake",
            ns: null,
            queueName: null);

        var options = services.GetRequiredService<IOptions<ServiceBusOptions>>().Value;

        Assert.True(options.IsConfigured);
    }

    [Fact]
    public void A_namespace_without_a_fully_qualified_host_name_fails_validation()
    {
        using var services = CreateServices(connectionString: null, ns: "not-a-host-name", queueName: null);

        Assert.Throws<OptionsValidationException>(
            () => services.GetRequiredService<IOptions<ServiceBusOptions>>().Value);
    }

    [Fact]
    public void A_fully_qualified_namespace_without_a_connection_string_is_valid()
    {
        using var services = CreateServices(
            connectionString: null, ns: "my-namespace.servicebus.windows.net", queueName: null);

        var options = services.GetRequiredService<IOptions<ServiceBusOptions>>().Value;

        Assert.True(options.IsConfigured);
    }

    [Fact]
    public void The_in_process_dispatcher_is_registered_when_service_bus_is_not_configured()
    {
        using var services = CreateServices(connectionString: null, ns: null, queueName: null);

        var dispatcher = services.GetRequiredService<IWorkflowStepDispatcher>();

        Assert.IsType<InProcessWorkflowStepDispatcher>(dispatcher);
    }

    [Fact]
    public async Task The_service_bus_dispatcher_is_registered_when_a_connection_string_is_configured()
    {
        // ServiceBusClient (held by ServiceBusWorkflowStepDispatcher) only implements
        // IAsyncDisposable, so the provider itself must be disposed asynchronously here.
        await using var services = CreateServices(
            connectionString: "Endpoint=sb://fake.servicebus.windows.net/;SharedAccessKeyName=fake;SharedAccessKey=fake",
            ns: null,
            queueName: null);

        var dispatcher = services.GetRequiredService<IWorkflowStepDispatcher>();

        Assert.IsType<ServiceBusWorkflowStepDispatcher>(dispatcher);
    }

    private static ServiceProvider CreateServices(string? connectionString, string? ns, string? queueName)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                [ServiceBusOptions.ConnectionStringConfigurationKey] = connectionString,
                [ServiceBusOptions.NamespaceConfigurationKey] = ns,
                [ServiceBusOptions.QueueNameConfigurationKey] = queueName
            })
            .Build();

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddAutoCastWorkflowDispatch(configuration);
        return services.BuildServiceProvider();
    }
}
