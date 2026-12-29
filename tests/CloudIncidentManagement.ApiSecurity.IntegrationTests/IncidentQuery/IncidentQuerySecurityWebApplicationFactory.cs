
extern alias Query;

using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;

using QueryIncidentQueryService =
    Query::IncidentQuery.Api.Services.IIncidentQueryService;

using QueryIncidentResponse =
    Query::IncidentQuery.Api.Contracts.IncidentResponse;

using QueryPagedResponse =
    Query::IncidentQuery.Api.Contracts.PagedResponse<
        Query::IncidentQuery.Api.Contracts.IncidentResponse>;

using QueryRedisHealthCheck =
    Query::IncidentQuery.Api.HealthChecks.RedisHealthCheck;

namespace CloudIncidentManagement.ApiSecurity.IntegrationTests;

public sealed class IncidentQuerySecurityWebApplicationFactory
    : WebApplicationFactory<QueryRedisHealthCheck>
{
    protected override void ConfigureWebApplicationBuilder(
        IHostApplicationBuilder builder)
    {
        builder.Configuration.AddInMemoryCollection(
            new Dictionary<string, string?>
            {
                ["Authentication:Mode"] = "LocalJwt",
                ["Redis:Configuration"] = "localhost:6379"
            });

        base.ConfigureWebApplicationBuilder(builder);
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment(Environments.Development);

        builder.ConfigureTestServices(services =>
        {
            TestJwtBearerConfiguration.Apply(services);

            services.RemoveAll<QueryIncidentQueryService>();

            services.AddSingleton<QueryIncidentQueryService>(
                new StubIncidentQueryService());
        });
    }

    private sealed class StubIncidentQueryService
        : QueryIncidentQueryService
    {
        public Task<QueryPagedResponse> GetIncidentsAsync(
            int page,
            int pageSize,
            string? severity,
            CancellationToken cancellationToken)
        {
            return Task.FromResult(
                new QueryPagedResponse(
                    Array.Empty<QueryIncidentResponse>(),
                    page,
                    pageSize,
                    0,
                    0));
        }

        public Task<QueryIncidentResponse?> GetIncidentByEventIdAsync(
            Guid eventId,
            CancellationToken cancellationToken)
        {
            return Task.FromResult<QueryIncidentResponse?>(null);
        }
    }
}
