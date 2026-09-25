using Testcontainers.PostgreSql;
using Npgsql;

namespace AutoCast.Tests.Infrastructure;

[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class PostgreSqlCollection : ICollectionFixture<PostgreSqlFixture>
{
    public const string Name = "PostgreSQL integration";
}

public sealed class PostgreSqlFixture : IAsyncLifetime
{
    private readonly PostgreSqlContainer _container = new PostgreSqlBuilder("postgres:17-alpine")
        .WithDatabase("autocast_tests")
        .WithUsername("autocast_tests")
        .WithPassword(Guid.NewGuid().ToString("N"))
        .Build();

    public string ConnectionString => _container.GetConnectionString();

    public async Task<IsolatedPostgreSqlDatabase> CreateIsolatedDatabaseAsync()
    {
        var databaseName = $"autocast_test_{Guid.NewGuid():N}";
        await using var connection = new NpgsqlConnection(ConnectionString);
        await connection.OpenAsync();

        await using var command = connection.CreateCommand();
        command.CommandText = $"CREATE DATABASE {databaseName}";
        await command.ExecuteNonQueryAsync();

        var databaseConnectionString = new NpgsqlConnectionStringBuilder(ConnectionString)
        {
            Database = databaseName
        };

        return new IsolatedPostgreSqlDatabase(ConnectionString, databaseName, databaseConnectionString.ConnectionString);
    }

    public Task InitializeAsync() => _container.StartAsync();

    public async Task DisposeAsync()
    {
        await _container.DisposeAsync();
    }
}

public sealed class IsolatedPostgreSqlDatabase(
    string administrativeConnectionString,
    string databaseName,
    string connectionString) : IAsyncDisposable
{
    public string ConnectionString { get; } = connectionString;

    public async ValueTask DisposeAsync()
    {
        await using var connection = new NpgsqlConnection(administrativeConnectionString);
        await connection.OpenAsync();

        await using var command = connection.CreateCommand();
        command.CommandText = $"DROP DATABASE IF EXISTS {databaseName} WITH (FORCE)";
        await command.ExecuteNonQueryAsync();
    }
}
