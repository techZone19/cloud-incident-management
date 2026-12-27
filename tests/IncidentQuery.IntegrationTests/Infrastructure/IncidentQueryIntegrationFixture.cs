
using IncidentProcessing.Worker.Persistence;
using IncidentQuery.Api.Data;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;

namespace IncidentQuery.IntegrationTests.Infrastructure;

public sealed class IncidentQueryIntegrationFixture : IAsyncLifetime
{
    private const string ExpectedDatabaseName =
        "CloudIncidentManagement_IntegrationTests";

    private readonly string _connectionString;
    private readonly DbContextOptions<IncidentDbContext> _writeOptions;
    private readonly DbContextOptions<IncidentReadDbContext> _readOptions;

    public IncidentQueryIntegrationFixture()
    {
        var configuration = new ConfigurationBuilder()
            .AddUserSecrets<IncidentQueryIntegrationFixture>(optional: false)
            .Build();

        _connectionString =
            configuration["ConnectionStrings:IncidentDatabase"]
            ?? throw new InvalidOperationException(
                "Integration-test database connection string is missing.");

        var sqlConnectionString =
            new SqlConnectionStringBuilder(_connectionString);

        if (!string.Equals(
                sqlConnectionString.InitialCatalog,
                ExpectedDatabaseName,
                StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException(
                $"Integration tests must use database '{ExpectedDatabaseName}'.");
        }

        _writeOptions = new DbContextOptionsBuilder<IncidentDbContext>()
            .UseSqlServer(_connectionString)
            .Options;

        _readOptions = new DbContextOptionsBuilder<IncidentReadDbContext>()
            .UseSqlServer(_connectionString)
            .Options;
    }

    public async Task InitializeAsync()
    {
        // Apply the existing Worker migrations to the integration database.
        await using var dbContext = CreateWriteDbContext();
        await dbContext.Database.MigrateAsync();
    }

    public Task DisposeAsync() => Task.CompletedTask;

    public IncidentDbContext CreateWriteDbContext() =>
        new(_writeOptions);

    public IncidentReadDbContext CreateReadDbContext() =>
        new(_readOptions);
}
