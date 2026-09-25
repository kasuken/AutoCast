using AutoCast.Application.Abstractions;
using AutoCast.Domain.Productions;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace AutoCast.Infrastructure.Persistence;

/// <summary>
/// <see cref="IWorkflowExecutionRepository"/> implementation backed by <see cref="AutoCastDbContext"/>.
/// </summary>
public sealed class EfWorkflowExecutionRepository(AutoCastDbContext dbContext) : IWorkflowExecutionRepository
{
    private readonly AutoCastDbContext _dbContext = dbContext ?? throw new ArgumentNullException(nameof(dbContext));

    /// <inheritdoc />
    public async Task<Production?> FindByProductionIdAsync(Guid productionId, CancellationToken cancellationToken)
    {
        var production = await _dbContext.Productions
            .SingleOrDefaultAsync(entity => entity.Id == productionId, cancellationToken)
            .ConfigureAwait(false);

        if (production is null)
        {
            return null;
        }

        await LoadWorkflowGraphAsync(production, cancellationToken).ConfigureAwait(false);
        return production;
    }

    /// <inheritdoc />
    public async Task<Production?> FindByWorkflowExecutionIdAsync(
        Guid workflowExecutionId,
        CancellationToken cancellationToken)
    {
        var productionId = await _dbContext.Set<WorkflowExecution>()
            .AsNoTracking()
            .Where(execution => execution.Id == workflowExecutionId)
            .Select(execution => (Guid?)execution.ProductionId)
            .SingleOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);

        return productionId is { } id
            ? await FindByProductionIdAsync(id, cancellationToken).ConfigureAwait(false)
            : null;
    }

    /// <inheritdoc />
    public async Task SaveChangesAsync(CancellationToken cancellationToken)
    {
        try
        {
            await _dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateConcurrencyException ex)
        {
            throw new ConcurrencyConflictException(
                "Another worker already saved conflicting changes to the same workflow execution.", ex);
        }
        catch (DbUpdateException ex) when (IsUniqueConstraintViolation(ex))
        {
            // Two racing writers can each load the same aggregate before either commits (e.g. two
            // concurrent retry requests for the same failed step) and both compute the same new
            // attempt row. The version-token check on the Production/WorkflowExecution row updates
            // does not, by itself, guarantee a DbUpdateConcurrencyException here: because EF sends
            // the whole unit-of-work as a single batched round trip, a unique-index violation raised
            // by a later statement in that same batch (inserting a duplicate WorkflowStep attempt)
            // surfaces as a raw DbUpdateException before the version mismatch on an earlier statement
            // is evaluated. Treat this the same as a version conflict: it always means another worker
            // already committed a conflicting change to the same execution.
            throw new ConcurrencyConflictException(
                "Another worker already saved conflicting changes to the same workflow execution.", ex);
        }
    }

    private static bool IsUniqueConstraintViolation(DbUpdateException exception) =>
        exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation };

    // The workflow execution and step collections are intentionally not exposed as EF navigation
    // properties on their owning entities (see DomainProductionModelConfiguration), so they must be
    // loaded explicitly by their backing field name for both reads and subsequent change tracking
    // of mutations. ApprovalEntries is included here (not just WorkflowEntries/StepEntries) because
    // approval pause/resume (EPIC-WF TASK-WF-08) needs Production.GetApproval to resolve the pending
    // approval after every reload - including the very first reload following a fresh
    // FindByWorkflowExecutionIdAsync/FindByProductionIdAsync call, not only after a later restart -
    // otherwise Production.DecideApproval throws "The approval does not belong to this production."
    // for a perfectly valid, persisted approval.
    private async Task LoadWorkflowGraphAsync(Production production, CancellationToken cancellationToken)
    {
        await _dbContext.Entry(production)
            .Collection("WorkflowEntries")
            .LoadAsync(cancellationToken)
            .ConfigureAwait(false);

        await _dbContext.Entry(production)
            .Collection("ApprovalEntries")
            .LoadAsync(cancellationToken)
            .ConfigureAwait(false);

        // Needed so a step's OutputAssetId/InputAssetId can be resolved to the produced/consumed
        // ProductionAsset (filename, URI, media type) when projecting persisted step history for
        // display (EPIC-WF TASK-WF-09), matching this method's own documented promise to load the
        // graph needed to inspect "partial outputs".
        await _dbContext.Entry(production)
            .Collection("AssetEntries")
            .LoadAsync(cancellationToken)
            .ConfigureAwait(false);

        foreach (var execution in production.WorkflowExecutions)
        {
            await _dbContext.Entry(execution)
                .Collection("StepEntries")
                .LoadAsync(cancellationToken)
                .ConfigureAwait(false);
        }
    }
}
