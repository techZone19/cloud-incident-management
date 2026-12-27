extern alias Worker;

using System.Net;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using HealthChecks.IntegrationTests;
using Xunit;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using WorkerSqlServerHealthCheck =
    Worker::IncidentProcessing.Worker.HealthChecks.SqlServerHealthCheck;

namespace HealthChecks.IntegrationTests.IncidentProcessing;

public sealed class IncidentProcessingWorkerHealthTests
    : IClassFixture<WebApplicationFactory<WorkerSqlServerHealthCheck>>
{
    private readonly WebApplicationFactory<WorkerSqlServerHealthCheck> _factory;

    public IncidentProcessingWorkerHealthTests(
        WebApplicationFactory<WorkerSqlServerHealthCheck> factory)
    {
        _factory = factory;
    }

    private WebApplicationFactory<WorkerSqlServerHealthCheck> CreateFactory(
        HealthStatus sqlStatus,
        HealthStatus messagingStatus)
    {
        return _factory.WithWebHostBuilder(builder =>
        {
            builder.ConfigureServices(services =>
            {
                services.AddLogging(logging =>
                {
                    logging.ClearProviders();
                });
            });

            builder.ConfigureTestServices(services =>
            {
                HealthCheckTestOverrides.Replace(
                    services,
                    ("sql-server", sqlStatus),
                    ("messaging", messagingStatus));
            });
        });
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
    public async Task HealthReady_ShouldReturnOk_WhenSqlAndMessagingAreHealthy()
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
    public async Task HealthReady_ShouldReturn503_WhenMessagingIsUnhealthy()
    {
        using var factory = CreateFactory(
            HealthStatus.Healthy,
            HealthStatus.Unhealthy);

        using var client = factory.CreateClient();

        var response = await client.GetAsync("/health/ready");

        Assert.Equal(
            HttpStatusCode.ServiceUnavailable,
            response.StatusCode);
    }

    [Fact]
    public async Task HealthReady_ShouldReturn503_WhenMessagingIsDegraded()
    {
        using var factory = CreateFactory(
            HealthStatus.Healthy,
            HealthStatus.Degraded);

        using var client = factory.CreateClient();

        var response = await client.GetAsync("/health/ready");

        Assert.Equal(
            HttpStatusCode.ServiceUnavailable,
            response.StatusCode);
    }
}
