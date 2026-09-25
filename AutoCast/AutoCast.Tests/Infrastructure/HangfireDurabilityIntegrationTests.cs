using AutoCast.Infrastructure.Configuration;
using AutoCast.Infrastructure.DependencyInjection;
using Hangfire;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Npgsql;

namespace AutoCast.Tests.Infrastructure;

/// <summary>
/// Verifies that Hangfire job storage is durable: jobs are recorded in PostgreSQL and remain
/// readable through a freshly built storage/service provider pointed at the same database,
/// proving they would survive an application restart (TASK-WF-01).
/// </summary>
[Collection(PostgreSqlCollection.Name)]
public sealed class HangfireDurabilityIntegrationTests(PostgreSqlFixture fixture)
{
    [Fact]
    [Trait("Category", "Integration")]
    public async Task Enqueued_job_runs_to_completion_and_survives_storage_recreation()
    {
        await using var database = await fixture.CreateIsolatedDatabaseAsync();

        var jobId = await RunJobToCompletionAsync(database.ConnectionString);

        await AssertHangfireSchemaExistsAsync(database.ConnectionString);
        await AssertJobIsPersistedAsSucceededAsync(database.ConnectionString, jobId);
    }

    private static async Task<string> RunJobToCompletionAsync(string connectionString)
    {
        await using var provider = BuildServiceProvider(connectionString);
        var hostedServices = provider.GetServices<IHostedService>().ToArray();

        foreach (var hostedService in hostedServices)
        {
            await hostedService.StartAsync(CancellationToken.None);
        }

        try
        {
            var client = provider.GetRequiredService<IBackgroundJobClient>();
            var marker = provider.GetRequiredService<JobExecutionMarker>();

            var jobId = client.Enqueue<RecordingJob>(job => job.Execute());

            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            await marker.Completed.WaitAsync(timeout.Token);

            return jobId;
        }
        finally
        {
            foreach (var hostedService in hostedServices)
            {
                await hostedService.StopAsync(CancellationToken.None);
            }
        }
    }

    private static async Task AssertHangfireSchemaExistsAsync(string connectionString)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();

        await using var command = connection.CreateCommand();
        command.CommandText =
            "SELECT COUNT(*) FROM information_schema.tables WHERE table_schema = 'hangfire' AND table_name = 'job'";
        var tableCount = (long)(await command.ExecuteScalarAsync())!;

        Assert.Equal(1, tableCount);
    }

    private static async Task AssertJobIsPersistedAsSucceededAsync(string connectionString, string jobId)
    {
        // Build a brand-new service provider (and therefore a brand-new Hangfire storage
        // connection) against the same database to simulate reading job state after a restart.
        await using var provider = BuildServiceProvider(connectionString);
        var storage = provider.GetRequiredService<JobStorage>();
        var monitoringApi = storage.GetMonitoringApi();

        var succeededJobs = monitoringApi.SucceededJobs(0, 100);

        Assert.Contains(succeededJobs, entry => entry.Key == jobId);
    }

    private static ServiceProvider BuildServiceProvider(string connectionString)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                [DatabaseOptions.ConnectionStringConfigurationKey] = connectionString
            })
            .Build();

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddAutoCastInfrastructure(configuration);
        services.AddAutoCastHangfire();
        services.AddSingleton<JobExecutionMarker>();
        services.AddTransient<RecordingJob>();

        return services.BuildServiceProvider();
    }

    /// <summary>
    /// Test-only Hangfire job payload: a job must be a resolvable, serializable method call, so
    /// completion is observed indirectly through the shared <see cref="JobExecutionMarker"/>
    /// rather than by capturing local test state.
    /// </summary>
    private sealed class RecordingJob(JobExecutionMarker marker)
    {
        public void Execute() => marker.Signal();
    }

    /// <summary>
    /// Signals when the Hangfire-invoked <see cref="RecordingJob"/> has executed, registered as a
    /// singleton so the same instance is observed by both the enqueuing test code and the
    /// DI-activated job instance.
    /// </summary>
    private sealed class JobExecutionMarker
    {
        private readonly TaskCompletionSource _completionSource =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task Completed => _completionSource.Task;

        public void Signal() => _completionSource.TrySetResult();
    }
}
