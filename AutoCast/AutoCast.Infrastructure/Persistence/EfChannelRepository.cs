using AutoCast.Application.Abstractions;
using AutoCast.Domain.Channels;
using Microsoft.EntityFrameworkCore;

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

        if (channel is null)
        {
            return null;
        }

        // The provider configuration collections are intentionally not exposed as EF navigation
        // properties (see DomainChannelModelConfiguration), so they must be loaded explicitly by
        // their backing field name for both reads and subsequent change tracking of mutations.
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

        return channel;
    }

    /// <inheritdoc />
    public Task SaveChangesAsync(CancellationToken cancellationToken) =>
        _dbContext.SaveChangesAsync(cancellationToken);
}
