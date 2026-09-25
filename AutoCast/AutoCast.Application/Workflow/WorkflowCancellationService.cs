using AutoCast.Application.Abstractions;
using AutoCast.Domain.Common;
using Microsoft.Extensions.Logging;

namespace AutoCast.Application.Workflow;

/// <summary>
/// The <see cref="IWorkflowCancellationService"/> implementation: persists cancellation of a
/// workflow execution via the domain's <see cref="Domain.Productions.Production.CancelWorkflow"/>
/// and then signals <see cref="IWorkflowExecutionCancellationRegistry"/> so a running stage effect
/// in this process observes it (EPIC-WF TASK-WF-06).
/// </summary>
/// <remarks>
/// Persistence happens *before* the in-process signal is raised, so by the time a cooperating stage
/// effect unwinds in response to the signal, the database already reflects the cancelled step and
/// execution - <see cref="WorkflowStepExecutor"/> has nothing further to persist when it observes
/// the cancellation, it only needs to stop. Requesting cancellation of an execution that already
/// reached a terminal status (completed or already cancelled) is treated as an idempotent no-op
/// rather than an error, since concurrent cancellation requests for the same execution are expected.
/// </remarks>
public sealed class WorkflowCancellationService : IWorkflowCancellationService
{
    private readonly IWorkflowExecutionRepository _repository;
    private readonly IWorkflowExecutionCancellationRegistry _cancellationRegistry;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<WorkflowCancellationService> _logger;

    /// <summary>
    /// Creates a <see cref="WorkflowCancellationService"/>.
    /// </summary>
    /// <param name="repository">The repository used to load and persist the owning production.</param>
    /// <param name="cancellationRegistry">The registry used to signal an in-flight stage effect.</param>
    /// <param name="timeProvider">The clock used to timestamp the cancellation.</param>
    /// <param name="logger">The logger used for idempotency and outcome diagnostics.</param>
    public WorkflowCancellationService(
        IWorkflowExecutionRepository repository,
        IWorkflowExecutionCancellationRegistry cancellationRegistry,
        TimeProvider timeProvider,
        ILogger<WorkflowCancellationService> logger)
    {
        ArgumentNullException.ThrowIfNull(repository);
        ArgumentNullException.ThrowIfNull(cancellationRegistry);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(logger);

        _repository = repository;
        _cancellationRegistry = cancellationRegistry;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    /// <inheritdoc />
    public async Task RequestCancellationAsync(Guid workflowExecutionId, CancellationToken cancellationToken)
    {
        var production = await _repository
            .FindByWorkflowExecutionIdAsync(workflowExecutionId, cancellationToken)
            .ConfigureAwait(false);
        if (production is null)
        {
            throw new InvalidOperationException($"Workflow execution '{workflowExecutionId}' does not exist.");
        }

        try
        {
            production.CancelWorkflow(workflowExecutionId, _timeProvider.GetUtcNow());
        }
        catch (DomainRuleViolationException ex)
        {
            _logger.LogInformation(
                ex,
                "Ignoring cancellation request for workflow execution {WorkflowExecutionId}: {Reason}",
                workflowExecutionId,
                ex.Message);
            return;
        }

        try
        {
            await _repository.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (ConcurrencyConflictException ex)
        {
            _logger.LogInformation(
                ex,
                "Lost the race to persist cancellation of workflow execution {WorkflowExecutionId}; " +
                "another worker already progressed it since it was loaded.",
                workflowExecutionId);
            return;
        }

        // Persisted first, signalled second: any in-flight stage effect that observes this signal
        // will find the database already consistent with "cancelled" once it unwinds.
        var signalled = _cancellationRegistry.RequestCancellation(workflowExecutionId);
        _logger.LogInformation(
            "Cancelled workflow execution {WorkflowExecutionId}; an in-flight step was {Signalled}.",
            workflowExecutionId,
            signalled ? "signalled to stop" : "not registered (nothing was running)");
    }
}
