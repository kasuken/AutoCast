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

        // EPIC-CONTENT's job handlers (ResearchTopicJob/GenerateScriptJob/ReviewScriptJob) and the
        // read-only Web pages backing TASK-CONTENT-03/TASK-CONTENT-06 all read/write
        // Production.ResearchDocuments and Production.Scripts on a Production loaded through this
        // same repository method, so those two navigations - and their own owned child collections,
        // which EF likewise will not populate without an explicit Load - must be loaded here too,
        // the same way the workflow graph above is.
        await _dbContext.Entry(production)
            .Collection("ResearchEntries")
            .LoadAsync(cancellationToken)
            .ConfigureAwait(false);
        foreach (var document in production.ResearchDocuments)
        {
            await _dbContext.Entry(document).Collection("SourceEntries").LoadAsync(cancellationToken).ConfigureAwait(false);
            await _dbContext.Entry(document).Collection("ClaimEntries").LoadAsync(cancellationToken).ConfigureAwait(false);
        }

        await _dbContext.Entry(production)
            .Collection("ScriptEntries")
            .LoadAsync(cancellationToken)
            .ConfigureAwait(false);
        foreach (var script in production.Scripts)
        {
            await _dbContext.Entry(script).Collection("SectionEntries").LoadAsync(cancellationToken).ConfigureAwait(false);
            await _dbContext.Entry(script).Collection("ReviewEntries").LoadAsync(cancellationToken).ConfigureAwait(false);
            foreach (var review in script.Reviews)
            {
                await _dbContext.Entry(review).Collection("Findings").LoadAsync(cancellationToken).ConfigureAwait(false);
            }
        }

        // TASK-APPROVAL-04: the pending-approval queue needs the Video gate's validation findings
        // and the Metadata gate's generated fields as review context, which - like every other
        // collection above - is not auto-loaded by EF. EPIC-MEDIA/EPIC-META's job handlers and
        // regeneration services (ValidateVideoJob, GenerateMetadataJob, ThumbnailSelectionService)
        // already read these navigations on a Production loaded through this same repository
        // method, so this was a pre-existing gap for a real (non-fake-repository) run, not
        // something newly introduced by the approval epic.
        await _dbContext.Entry(production)
            .Collection("VideoRenderEntries")
            .LoadAsync(cancellationToken)
            .ConfigureAwait(false);
        foreach (var render in production.VideoRenders)
        {
            await _dbContext.Entry(render).Collection("SceneEntries").LoadAsync(cancellationToken).ConfigureAwait(false);
            await _dbContext.Entry(render).Collection("ValidationFindingEntries").LoadAsync(cancellationToken).ConfigureAwait(false);
        }

        await _dbContext.Entry(production)
            .Collection("ThumbnailEntries")
            .LoadAsync(cancellationToken)
            .ConfigureAwait(false);
        foreach (var thumbnail in production.Thumbnails)
        {
            await _dbContext.Entry(thumbnail).Collection("CandidateEntries").LoadAsync(cancellationToken).ConfigureAwait(false);
        }

        await _dbContext.Entry(production)
            .Collection("MetadataEntries")
            .LoadAsync(cancellationToken)
            .ConfigureAwait(false);
        foreach (var metadata in production.PublicationMetadataVersions)
        {
            await _dbContext.Entry(metadata).Collection("TitleEntries").LoadAsync(cancellationToken).ConfigureAwait(false);
            await _dbContext.Entry(metadata).Collection("ChapterEntries").LoadAsync(cancellationToken).ConfigureAwait(false);
        }
    }
}
