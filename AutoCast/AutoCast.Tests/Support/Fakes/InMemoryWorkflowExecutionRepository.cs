using AutoCast.Application.Abstractions;
using AutoCast.Domain.Productions;

namespace AutoCast.Tests.Support.Fakes;

/// <summary>
/// An in-memory <see cref="IWorkflowExecutionRepository"/> test double backed by a single seeded
/// <see cref="Production"/>, used to exercise <see cref="AutoCast.Application.Workflow.WorkflowStepExecutor"/>
/// and <see cref="AutoCast.Application.Workflow.WorkflowRetryProcessor"/> telemetry (TASK-OBS-02) as
/// a pure unit test, without a real database.
/// </summary>
/// <remarks>
/// Deliberately does not model optimistic concurrency conflicts: <see cref="SaveChangesAsync"/>
/// always succeeds. Tests exercising the concurrency-conflict path already do so against the real
/// EF-backed repository in <c>WorkflowStepExecutorTests</c> (integration tests).
/// </remarks>
public sealed class InMemoryWorkflowExecutionRepository : IWorkflowExecutionRepository
{
    private readonly Production _production;

    /// <summary>Creates an <see cref="InMemoryWorkflowExecutionRepository"/> seeded with a single production.</summary>
    /// <param name="production">The production to serve for every lookup.</param>
    public InMemoryWorkflowExecutionRepository(Production production)
    {
        ArgumentNullException.ThrowIfNull(production);
        _production = production;
    }

    /// <inheritdoc />
    public Task<Production?> FindByProductionIdAsync(Guid productionId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(_production.Id == productionId ? _production : null);
    }

    /// <inheritdoc />
    public Task<Production?> FindByWorkflowExecutionIdAsync(Guid workflowExecutionId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var owns = _production.WorkflowExecutions.Any(execution => execution.Id == workflowExecutionId);
        return Task.FromResult(owns ? _production : null);
    }

    /// <inheritdoc />
    public Task SaveChangesAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.CompletedTask;
    }
}
