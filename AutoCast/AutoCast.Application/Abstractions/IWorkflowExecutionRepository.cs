using AutoCast.Domain.Productions;

namespace AutoCast.Application.Abstractions;

/// <summary>
/// A persistence abstraction for loading and saving the <see cref="Production"/> aggregate that
/// owns workflow executions and their steps, allowing application services to remain independent
/// of the concrete persistence technology.
/// </summary>
/// <remarks>
/// <see cref="WorkflowExecution"/> and <see cref="WorkflowStep"/> are not independent aggregate
/// roots: every mutation (starting, completing, failing, or cancelling a step) must go through the
/// owning <see cref="Production"/> to preserve its production-level invariants (state transitions,
/// failed-stage tracking, pending-approval tracking, and so on). This repository therefore always
/// loads and saves the owning <see cref="Production"/>.
/// </remarks>
public interface IWorkflowExecutionRepository
{
    /// <summary>
    /// Finds the production with the given identifier, including the full workflow execution and
    /// step graph needed to inspect and mutate in-flight progress (partial outputs, active steps,
    /// and steps waiting for approval).
    /// </summary>
    /// <param name="productionId">The identifier of the production to load.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The matching <see cref="Production"/>, or <see langword="null"/> when none exists.</returns>
    Task<Production?> FindByProductionIdAsync(Guid productionId, CancellationToken cancellationToken);

    /// <summary>
    /// Finds the production that owns the workflow execution with the given identifier, including
    /// the full workflow execution and step graph needed to inspect and mutate in-flight progress.
    /// </summary>
    /// <param name="workflowExecutionId">The identifier of the owned workflow execution.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The owning <see cref="Production"/>, or <see langword="null"/> when none exists.</returns>
    Task<Production?> FindByWorkflowExecutionIdAsync(Guid workflowExecutionId, CancellationToken cancellationToken);

    /// <summary>
    /// Persists any pending changes made to previously loaded aggregates.
    /// </summary>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <exception cref="ConcurrencyConflictException">
    /// A concurrent writer already committed conflicting changes to the same aggregate since it
    /// was loaded (optimistic concurrency, keyed on <see cref="Production.Version"/>).
    /// </exception>
    Task SaveChangesAsync(CancellationToken cancellationToken);
}
