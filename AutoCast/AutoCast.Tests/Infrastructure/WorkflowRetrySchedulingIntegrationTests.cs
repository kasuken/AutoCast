using AutoCast.Application.Workflow;
using AutoCast.Infrastructure.Configuration;
using AutoCast.Infrastructure.DependencyInjection;
using AutoCast.Infrastructure.Workflow;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace AutoCast.Tests.Infrastructure;

/// <summary>
/// Verifies that the TASK-WF-05 retry-scheduling seam (<see cref="WorkflowRetryPolicy"/>,
/// <see cref="IWorkflowRetryScheduler"/>, <see cref="IWorkflowRetryProcessor"/>) resolves and
/// schedules a durable Hangfire job when composed together with <c>AddAutoCastHangfire</c> and
/// <c>AddAutoCastWorkflowDispatch</c>, the same composition <c>AutoCast.Web/Program.cs</c> uses.
/// </summary>
/// <remarks>
/// Unlike <see cref="WorkflowStepExecutorTests"/> (which constructs <c>WorkflowStepExecutor</c>
/// directly to isolate the idempotency guard), this test resolves every workflow-retry service
/// from a real dependency-injection container backed by a real Hangfire/PostgreSQL storage, so it
/// is the only test guarding against a captive-dependency or missing-registration regression in
/// <see cref="HangfireWorkflowRetryScheduler"/>'s dependence on <see cref="IBackgroundJobClient"/>.
/// </remarks>
[Collection(PostgreSqlCollection.Name)]
public sealed class WorkflowRetrySchedulingIntegrationTests(PostgreSqlFixture fixture)
{
    [Fact]
    [Trait("Category", "Integration")]
    public async Task The_retry_scheduling_seam_resolves_to_the_hangfire_backed_implementations()
    {
        await using var database = await fixture.CreateIsolatedDatabaseAsync();
        await using var provider = BuildServiceProvider(database.ConnectionString);

        Assert.IsType<HangfireWorkflowRetryScheduler>(provider.GetRequiredService<IWorkflowRetryScheduler>());

        await using var scope = provider.CreateAsyncScope();
        Assert.IsType<WorkflowRetryProcessor>(scope.ServiceProvider.GetRequiredService<IWorkflowRetryProcessor>());
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task Scheduling_a_retry_persists_a_durable_hangfire_job_for_the_retry_processor()
    {
        await using var database = await fixture.CreateIsolatedDatabaseAsync();
        await using var provider = BuildServiceProvider(database.ConnectionString);

        var scheduler = provider.GetRequiredService<IWorkflowRetryScheduler>();
        var request = WorkflowRetryRequest.Create(
            Guid.NewGuid(), Guid.NewGuid(), "generate-thumbnail", inputAssetId: null);

        await scheduler.ScheduleRetryAsync(request, TimeSpan.FromMinutes(5), CancellationToken.None);

        // Assert against the raw Hangfire PostgreSQL schema rather than the monitoring API: the
        // installed Hangfire.PostgreSql storage version leaves ScheduledJobDto.Job/StateData
        // unpopulated for the "Scheduled" state, so the durable row itself is the reliable signal.
        await using var connection = new NpgsqlConnection(database.ConnectionString);
        await connection.OpenAsync();

        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT j.invocationdata
            FROM hangfire.job j
            JOIN hangfire.state s ON s.id = j.stateid
            WHERE s.name = 'Scheduled'
            """;
        await using var reader = await command.ExecuteReaderAsync();

        Assert.True(await reader.ReadAsync(), "Expected a durably scheduled Hangfire job row.");
        var invocationData = reader.GetString(0);
        Assert.Contains(nameof(IWorkflowRetryProcessor), invocationData, StringComparison.Ordinal);
        Assert.Contains(nameof(IWorkflowRetryProcessor.ProcessRetryAsync), invocationData, StringComparison.Ordinal);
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
        services.AddAutoCastWorkflowDispatch(configuration);

        return services.BuildServiceProvider();
    }
}
