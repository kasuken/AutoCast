using AutoCast.Application.Abstractions;
using AutoCast.Domain.Productions;

namespace AutoCast.Tests.Support.Fakes;

/// <summary>
/// An in-memory <see cref="IWorkflowExecutionRepository"/> test double seeded with several
/// <see cref="Production"/>s, used to exercise <c>ProductionHealthDetector</c> (TASK-OBS-05), which -
/// unlike <see cref="WorkflowStepExecutor"/>'s single-production tests - must scan every Production a
/// channel owns in one detection cycle.
/// </summary>
public sealed class InMemoryMultiProductionWorkflowExecutionRepository : IWorkflowExecutionRepository
{
    private readonly Dictionary<Guid, Production> _productions;

    public InMemoryMultiProductionWorkflowExecutionRepository(IEnumerable<Production> productions)
    {
        ArgumentNullException.ThrowIfNull(productions);
        _productions = productions.ToDictionary(production => production.Id);
    }

    /// <inheritdoc />
    public Task<Production?> FindByProductionIdAsync(Guid productionId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(_productions.GetValueOrDefault(productionId));
    }

    /// <inheritdoc />
    public Task<Production?> FindByWorkflowExecutionIdAsync(Guid workflowExecutionId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(_productions.Values.FirstOrDefault(
            production => production.WorkflowExecutions.Any(execution => execution.Id == workflowExecutionId)));
    }

    /// <inheritdoc />
    public Task SaveChangesAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.CompletedTask;
    }
}
