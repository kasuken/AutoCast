using AutoCast.Domain.Channels;
using AutoCast.Domain.Productions;
using AutoCast.Infrastructure.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace AutoCast.Infrastructure.Persistence;

/// <summary>
/// Entity Framework Core context for application identity and persisted domain data.
/// </summary>
public sealed class AutoCastDbContext(DbContextOptions<AutoCastDbContext> options)
    : IdentityDbContext<ApplicationUser>(options)
{
    public DbSet<Channel> Channels => Set<Channel>();

    public DbSet<Production> Productions => Set<Production>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        DomainChannelModelConfiguration.Configure(modelBuilder);
        DomainProductionModelConfiguration.Configure(modelBuilder);
        ConfigureClientGeneratedDomainKeys(modelBuilder);
    }

    private static void ConfigureClientGeneratedDomainKeys(ModelBuilder modelBuilder)
    {
        foreach (var entityType in modelBuilder.Model.GetEntityTypes())
        {
            if (entityType.ClrType.Namespace?.StartsWith("AutoCast.Domain.", StringComparison.Ordinal) != true)
            {
                continue;
            }

            var primaryKey = entityType.FindPrimaryKey();
            if (primaryKey?.Properties.Count != 1)
            {
                continue;
            }

            var keyProperty = primaryKey.Properties[0];
            if (keyProperty.Name == "Id" && keyProperty.ClrType == typeof(Guid))
            {
                modelBuilder.Entity(entityType.ClrType)
                    .Property(typeof(Guid), "Id")
                    .ValueGeneratedNever();
            }
        }
    }
}
