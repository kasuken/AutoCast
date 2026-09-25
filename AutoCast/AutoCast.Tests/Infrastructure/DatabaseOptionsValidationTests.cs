using AutoCast.Infrastructure.Configuration;
using AutoCast.Infrastructure.DependencyInjection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace AutoCast.Tests.Infrastructure;

public sealed class DatabaseOptionsValidationTests
{
    [Fact]
    public void Missing_connection_string_fails_with_an_actionable_message()
    {
        using var services = CreateServices(connectionString: null);

        var exception = Assert.Throws<OptionsValidationException>(
            () => services.GetRequiredService<IOptions<DatabaseOptions>>().Value);

        Assert.Contains(DatabaseOptions.ConnectionStringConfigurationKey, exception.Message, StringComparison.Ordinal);
        Assert.Contains("user secrets", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Malformed_connection_string_fails_without_echoing_its_value()
    {
        const string secret = "do-not-echo-this-value";
        using var services = CreateServices(
            $"Host=localhost;Database=autocast;Username=autocast;Password={secret};UnknownSetting=invalid");

        var exception = Assert.Throws<OptionsValidationException>(
            () => services.GetRequiredService<IOptions<DatabaseOptions>>().Value);

        Assert.Contains(DatabaseOptions.ConnectionStringConfigurationKey, exception.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(secret, exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Valid_connection_string_is_bound_to_typed_options()
    {
        const string connectionString = "Host=localhost;Database=autocast;Username=autocast";
        using var services = CreateServices(connectionString);

        var options = services.GetRequiredService<IOptions<DatabaseOptions>>().Value;

        Assert.Equal(connectionString, options.ConnectionString);
    }

    private static ServiceProvider CreateServices(string? connectionString)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                [DatabaseOptions.ConnectionStringConfigurationKey] = connectionString
            })
            .Build();

        var services = new ServiceCollection();
        services.AddAutoCastInfrastructure(configuration);
        return services.BuildServiceProvider();
    }
}
