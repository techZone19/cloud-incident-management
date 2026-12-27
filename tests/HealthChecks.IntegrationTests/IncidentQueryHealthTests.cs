extern alias Query;

using System.Net;
using HealthChecks.IntegrationTests;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;
using QueryRedisHealthCheck =
    Query::IncidentQuery.Api.HealthChecks.RedisHealthCheck;

namespace HealthChecks.IntegrationTests.IncidentQuery;

public sealed class IncidentQueryHealthTests
{
    private static IncidentQueryWebApplicationFactory CreateFactory(
        HealthStatus sqlStatus,
        HealthStatus redisStatus)
    {
        return new IncidentQueryWebApplicationFactory(
            sqlStatus,
            redisStatus);
    }

    [Fact]
    public async Task HealthLive_ShouldReturnOk_WhenDependenciesAreUnhealthy()
    {
        using var factory = CreateFactory(
            HealthStatus.Unhealthy,
            HealthStatus.Unhealthy);

        using var client = factory.CreateClient();

        var response = await client.GetAsync("/health/live");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task HealthReady_ShouldReturnOk_WhenSqlAndRedisAreHealthy()
    {
        using var factory = CreateFactory(
            HealthStatus.Healthy,
            HealthStatus.Healthy);

        using var client = factory.CreateClient();

        var response = await client.GetAsync("/health/ready");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task HealthReady_ShouldReturn503_WhenSqlIsUnhealthy()
    {
        using var factory = CreateFactory(
            HealthStatus.Unhealthy,
            HealthStatus.Healthy);

        using var client = factory.CreateClient();

        var response = await client.GetAsync("/health/ready");

        Assert.Equal(
            HttpStatusCode.ServiceUnavailable,
            response.StatusCode);
    }

    [Fact]
    public async Task HealthReady_ShouldReturnOk_WhenRedisIsDegraded()
    {
        using var factory = CreateFactory(
            HealthStatus.Healthy,
            HealthStatus.Degraded);

        using var client = factory.CreateClient();

        var response = await client.GetAsync("/health/ready");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }
}

internal sealed class IncidentQueryWebApplicationFactory(
    HealthStatus sqlStatus,
    HealthStatus redisStatus)
    : WebApplicationFactory<QueryRedisHealthCheck>
{
    protected override void ConfigureWebApplicationBuilder(
        IHostApplicationBuilder hostApplicationBuilder)
    {
        hostApplicationBuilder.Configuration.AddInMemoryCollection(
            new Dictionary<string, string?>
            {
                ["Redis:Configuration"] = "localhost:6379"
            });

        base.ConfigureWebApplicationBuilder(hostApplicationBuilder);
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);

        builder.ConfigureTestServices(services =>
        {
            HealthCheckTestOverrides.Replace(
                services,
                ("sql-server", sqlStatus),
                ("redis", redisStatus));
        });
    }
}
