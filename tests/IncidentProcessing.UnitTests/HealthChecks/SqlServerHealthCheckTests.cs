using IncidentProcessing.Worker.HealthChecks;
using IncidentProcessing.Worker.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace IncidentProcessing.UnitTests.HealthChecks;

public class SqlServerHealthCheckTests
{
    [Fact]
    public async Task CheckHealthAsync_ShouldReturnHealthy_WhenDatabaseIsAvailable()
    {
        var options = new DbContextOptionsBuilder<IncidentDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;

        var factory = new TestDbContextFactory(options);
        var check = new SqlServerHealthCheck(factory);

        var result = await check.CheckHealthAsync(CreateContext(check));

        Assert.Equal(HealthStatus.Healthy, result.Status);
    }

    [Fact]
    public async Task CheckHealthAsync_ShouldReturnUnhealthy_WhenDatabaseCheckThrows()
    {
        var check = new SqlServerHealthCheck(
            new ThrowingDbContextFactory());

        var result = await check.CheckHealthAsync(CreateContext(check));

        Assert.Equal(HealthStatus.Unhealthy, result.Status);
        Assert.NotNull(result.Exception);
    }

    private static HealthCheckContext CreateContext(IHealthCheck check)
    {
        return new HealthCheckContext
        {
            Registration = new HealthCheckRegistration(
                "sql-server",
                check,
                HealthStatus.Unhealthy,
                [])
        };
    }

    private sealed class TestDbContextFactory(
        DbContextOptions<IncidentDbContext> options)
        : IDbContextFactory<IncidentDbContext>
    {
        public IncidentDbContext CreateDbContext() => new(options);

        public Task<IncidentDbContext> CreateDbContextAsync(
            CancellationToken cancellationToken = default)
        {
            return Task.FromResult(CreateDbContext());
        }
    }

    private sealed class ThrowingDbContextFactory
        : IDbContextFactory<IncidentDbContext>
    {
        public IncidentDbContext CreateDbContext()
        {
            throw new InvalidOperationException("Database unavailable.");
        }

        public Task<IncidentDbContext> CreateDbContextAsync(
            CancellationToken cancellationToken = default)
        {
            throw new InvalidOperationException("Database unavailable.");
        }
    }
}
