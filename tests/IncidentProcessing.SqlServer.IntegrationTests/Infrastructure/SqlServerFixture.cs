
using IncidentProcessing.Worker.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace IncidentProcessing.SqlServer.IntegrationTests.Infrastructure;

public sealed class SqlServerFixture : IAsyncLifetime
{
    private const string ExpectedDatabaseName =
        "CloudIncidentManagement_IntegrationTests";

    private readonly DbContextOptions<IncidentDbContext> _options;

    public SqlServerFixture()
    {
        var configuration = new ConfigurationBuilder()
            .AddUserSecrets<SqlServerFixture>(optional: false)
            .Build();

        var connectionString =
            configuration["ConnectionStrings:IncidentDatabase"];

        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw new InvalidOperationException(
                "Integration-test database connection string is missing.");
        }

        var sqlConnectionString =
            new SqlConnectionStringBuilder(connectionString);

        if (!string.Equals(
                sqlConnectionString.InitialCatalog,
                ExpectedDatabaseName,
                StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException(
                $"Integration tests must use database " +
                $"'{ExpectedDatabaseName}'.");
        }

        _options = new DbContextOptionsBuilder<IncidentDbContext>()
            .UseSqlServer(connectionString)
            .Options;
    }

    public async Task InitializeAsync()
    {
        await using var dbContext = CreateDbContext();

        await dbContext.Database.MigrateAsync();
    }

    public Task DisposeAsync()
    {
        return Task.CompletedTask;
    }

    public IncidentDbContext CreateDbContext(params IInterceptor[] interceptors)
    {
        var optionsBuilder =
            new DbContextOptionsBuilder<IncidentDbContext>(_options);

        if (interceptors.Length > 0)
        {
            optionsBuilder.AddInterceptors(interceptors);
        }

        return new IncidentDbContext(optionsBuilder.Options);
    }

    public IDbContextFactory<IncidentDbContext> CreateDbContextFactory(
    params IInterceptor[] interceptors)
    {
        var optionsBuilder =
            new DbContextOptionsBuilder<IncidentDbContext>(_options);

        if (interceptors.Length > 0)
        {
            optionsBuilder.AddInterceptors(interceptors);
        }

        return new TestIncidentDbContextFactory(optionsBuilder.Options);
    }

    private sealed class TestIncidentDbContextFactory(
    DbContextOptions<IncidentDbContext> options)
    : IDbContextFactory<IncidentDbContext>
    {
        public IncidentDbContext CreateDbContext()
        {
            return new IncidentDbContext(options);
        }

        public Task<IncidentDbContext> CreateDbContextAsync(
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();

            return Task.FromResult(CreateDbContext());
        }
    }
}
