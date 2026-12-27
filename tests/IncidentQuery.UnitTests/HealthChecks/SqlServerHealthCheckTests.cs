using IncidentQuery.Api.Data;
using IncidentQuery.Api.HealthChecks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace IncidentQuery.UnitTests.HealthChecks;

public class SqlServerHealthCheckTests
{
    [Fact]
    public async Task CheckHealthAsync_ShouldReturnHealthy_WhenDatabaseIsAvailable()
    {
        var services = new ServiceCollection();

        services.AddDbContext<IncidentReadDbContext>(options =>
            options.UseInMemoryDatabase(Guid.NewGuid().ToString()));

        using var provider = services.BuildServiceProvider();

        var check = new SqlServerHealthCheck(
            provider.GetRequiredService<IServiceScopeFactory>());

        var result = await check.CheckHealthAsync(CreateContext(check));

        Assert.Equal(HealthStatus.Healthy, result.Status);
    }

    [Fact]
    public async Task CheckHealthAsync_ShouldReturnUnhealthy_WhenDatabaseCheckThrows()
    {
        var check = new SqlServerHealthCheck(new ThrowingScopeFactory());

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

    private sealed class ThrowingScopeFactory : IServiceScopeFactory
    {
        public IServiceScope CreateScope()
        {
            throw new InvalidOperationException("Database unavailable.");
        }
    }
}
