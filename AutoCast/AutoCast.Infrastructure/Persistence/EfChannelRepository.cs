using AutoCast.Application.Abstractions;
using AutoCast.Domain.Channels;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace AutoCast.Infrastructure.Persistence;

/// <summary>
/// <see cref="IChannelRepository"/> implementation backed by <see cref="AutoCastDbContext"/>.
/// </summary>
public sealed class EfChannelRepository(AutoCastDbContext dbContext) : IChannelRepository
{
    private readonly AutoCastDbContext _dbContext = dbContext ?? throw new ArgumentNullException(nameof(dbContext));

    /// <inheritdoc />
    public async Task<Channel?> FindAsync(Guid channelId, CancellationToken cancellationToken)
    {
        var channel = await _dbContext.Channels
            .Include(entity => entity.Profile)
            .Include(entity => entity.Strategy)
            .Include(entity => entity.Calendar)
            .SingleOrDefaultAsync(entity => entity.Id == channelId, cancellationToken)
            .ConfigureAwait(false);

        if (channel is not null)
        {
            await LoadChannelGraphAsync(channel, cancellationToken).ConfigureAwait(false);
        }

        return channel;
    }

    /// <inheritdoc />
    public async Task<Channel?> FindByOwnerAsync(string ownerUserId, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(ownerUserId);

        var channel = await _dbContext.Channels
            .Include(entity => entity.Profile)
            .Include(entity => entity.Strategy)
            .Include(entity => entity.Calendar)
            .SingleOrDefaultAsync(entity => entity.OwnerUserId == ownerUserId, cancellationToken)
            .ConfigureAwait(false);

        if (channel is not null)
        {
            await LoadChannelGraphAsync(channel, cancellationToken).ConfigureAwait(false);
        }

        return channel;
    }

    /// <inheritdoc />
    public async Task<Channel?> FindAnyAsync(CancellationToken cancellationToken)
    {
        var channel = await _dbContext.Channels
            .Include(entity => entity.Profile)
            .Include(entity => entity.Strategy)
            .Include(entity => entity.Calendar)
            .OrderBy(entity => entity.Id)
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);

        if (channel is not null)
        {
            await LoadChannelGraphAsync(channel, cancellationToken).ConfigureAwait(false);
        }

        return channel;
    }

    /// <inheritdoc />
    public Task<Channel?> ReloadAsync(Guid channelId, CancellationToken cancellationToken)
    {
        // Clearing the change tracker detaches every previously tracked entity in this
        // DbContext, so the subsequent FindAsync executes a genuinely fresh query and
        // materializes new entity instances from current database values, rather than EF's
        // identity map handing back the same stale, already-tracked Channel instance.
        _dbContext.ChangeTracker.Clear();
        return FindAsync(channelId, cancellationToken);
    }

    /// <inheritdoc />
    public Task AddAsync(Channel channel, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(channel);
        cancellationToken.ThrowIfCancellationRequested();
        _dbContext.Channels.Add(channel);
        return Task.CompletedTask;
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
                "Another request already saved conflicting changes to the same channel.", ex);
        }
        catch (DbUpdateException ex) when (IsUniqueConstraintViolation(ex, "IX_Channels_OwnerUserId"))
        {
            throw new DuplicateChannelOwnerException(
                "This user already owns a channel; only one channel per user is supported.", ex);
        }
        catch (DbUpdateException ex) when (IsUniqueConstraintViolation(ex))
        {
            // Mirrors EfWorkflowExecutionRepository: a batched unit-of-work can surface a
            // unique-index violation from a later statement (e.g. a duplicate planned calendar
            // slot created by a racing request) before an earlier statement's version mismatch is
            // evaluated. Treat it the same as a version conflict.
            throw new ConcurrencyConflictException(
                "Another request already saved conflicting changes to the same channel.", ex);
        }
    }

    private static bool IsUniqueConstraintViolation(DbUpdateException exception, string? constraintName = null)
    {
        if (exception.InnerException is not PostgresException { SqlState: PostgresErrorCodes.UniqueViolation } postgresException)
        {
            return false;
        }

        return constraintName is null || string.Equals(postgresException.ConstraintName, constraintName, StringComparison.Ordinal);
    }

    // The idea, calendar-slot, provider-configuration, and related collections are intentionally
    // not exposed as EF navigation properties on their owning entities (see
    // DomainChannelModelConfiguration), so they must be loaded explicitly by their backing field
    // name for both reads and subsequent change tracking of mutations.
    private async Task LoadChannelGraphAsync(Channel channel, CancellationToken cancellationToken)
    {
        await _dbContext.Entry(channel)
            .Collection("IdeaEntries")
            .LoadAsync(cancellationToken)
            .ConfigureAwait(false);

        await _dbContext.Entry(channel)
            .Collection("ProductionEntries")
            .LoadAsync(cancellationToken)
            .ConfigureAwait(false);

        await _dbContext.Entry(channel.Calendar)
            .Collection("SlotEntries")
            .LoadAsync(cancellationToken)
            .ConfigureAwait(false);

        foreach (var slot in channel.Calendar.Slots)
        {
            await _dbContext.Entry(slot)
                .Collection("RescheduleEntries")
                .LoadAsync(cancellationToken)
                .ConfigureAwait(false);
        }

        await _dbContext.Entry(channel)
            .Collection("ProviderConfigurationEntries")
            .LoadAsync(cancellationToken)
            .ConfigureAwait(false);

        foreach (var configuration in channel.ProviderConfigurations)
        {
            await _dbContext.Entry(configuration)
                .Collection("SettingEntries")
                .LoadAsync(cancellationToken)
                .ConfigureAwait(false);
            await _dbContext.Entry(configuration)
                .Collection("SecretReferenceEntries")
                .LoadAsync(cancellationToken)
                .ConfigureAwait(false);
        }
    }
}
