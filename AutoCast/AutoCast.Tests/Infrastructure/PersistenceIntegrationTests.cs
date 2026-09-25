using AutoCast.Infrastructure.Identity;
using AutoCast.Infrastructure.Persistence;
using AutoCast.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace AutoCast.Tests.Infrastructure;

[Collection(PostgreSqlCollection.Name)]
public sealed class PersistenceIntegrationTests(PostgreSqlFixture fixture)
{
    [Fact]
    [Trait("Category", "Integration")]
    public async Task Migrations_create_a_postgres_schema_that_persists_identity_users()
    {
        await using var database = await fixture.CreateIsolatedDatabaseAsync();
        using var factory = new AutoCastWebApplicationFactory(database.ConnectionString);
        await using var scope = factory.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<AutoCastDbContext>();

        await context.Database.MigrateAsync();

        var user = new TestIdentityUserBuilder().Build();
        context.Users.Add(user);
        await context.SaveChangesAsync();

        var persistedUser = await context.Users.SingleAsync(candidate => candidate.Id == user.Id);
        Assert.Equal(user.Email, persistedUser.Email);
        Assert.True(await context.Database.CanConnectAsync());
    }
}
