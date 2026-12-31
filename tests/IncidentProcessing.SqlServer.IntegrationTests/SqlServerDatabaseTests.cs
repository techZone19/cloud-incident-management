
using IncidentProcessing.SqlServer.IntegrationTests.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace IncidentProcessing.SqlServer.IntegrationTests;

[Collection(SqlServerTestCollection.Name)]
public sealed class SqlServerDatabaseTests
{
    private readonly SqlServerFixture _fixture;

    public SqlServerDatabaseTests(SqlServerFixture fixture)
    {
        _fixture = fixture;
    }

    [Fact]
    public async Task Database_ShouldConnect_AndHaveMigrationsApplied()
    {
        await using var dbContext = _fixture.CreateDbContext();

        var databaseName =
            dbContext.Database.GetDbConnection().Database;

        Assert.Equal(
            "CloudIncidentManagement_IntegrationTests",
            databaseName);

        Assert.True(await dbContext.Database.CanConnectAsync());

        var pendingMigrations =
            await dbContext.Database.GetPendingMigrationsAsync();

        Assert.Empty(pendingMigrations);

        // Also verifies that the Incidents table exists.
        await dbContext.Incidents.CountAsync();
    }


    [Fact]
    public async Task Database_MigrateAsync_ShouldBeIdempotent()
    {
        await using var dbContext = _fixture.CreateDbContext();

        await dbContext.Database.MigrateAsync();

        var pendingMigrations =
            await dbContext.Database.GetPendingMigrationsAsync();

        Assert.Empty(pendingMigrations);

        Assert.True(await dbContext.Database.CanConnectAsync());
    }

}
