using Microsoft.Extensions.Options;
using Npgsql;

namespace AutoCast.Infrastructure.Configuration;

internal sealed class DatabaseOptionsValidator : IValidateOptions<DatabaseOptions>
{
    public ValidateOptionsResult Validate(string? name, DatabaseOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        if (string.IsNullOrWhiteSpace(options.ConnectionString))
        {
            return ValidateOptionsResult.Fail(
                $"Required configuration '{DatabaseOptions.ConnectionStringConfigurationKey}' is missing. " +
                "Set it in user secrets for local development or inject it from a secret store in hosted environments.");
        }

        try
        {
            var connectionString = new NpgsqlConnectionStringBuilder(options.ConnectionString);
            if (string.IsNullOrWhiteSpace(connectionString.Database)
                || string.IsNullOrWhiteSpace(connectionString.Username))
            {
                return ValidateOptionsResult.Fail(
                    $"Configuration '{DatabaseOptions.ConnectionStringConfigurationKey}' must include a database and username.");
            }
        }
        catch (ArgumentException)
        {
            return ValidateOptionsResult.Fail(
                $"Configuration '{DatabaseOptions.ConnectionStringConfigurationKey}' must be a valid PostgreSQL connection string.");
        }

        return ValidateOptionsResult.Success;
    }
}
