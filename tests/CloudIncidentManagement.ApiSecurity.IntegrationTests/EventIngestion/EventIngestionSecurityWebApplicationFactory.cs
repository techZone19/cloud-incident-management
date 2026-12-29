using EventIngestion.Api.Services;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;

namespace CloudIncidentManagement.ApiSecurity.IntegrationTests;

public sealed class EventIngestionSecurityWebApplicationFactory
    : WebApplicationFactory<global::Program>
{
    protected override void ConfigureWebApplicationBuilder(
    IHostApplicationBuilder builder)
    {
        builder.Configuration.AddInMemoryCollection(
            new Dictionary<string, string?>
            {
                ["Authentication:Mode"] = "LocalJwt",
                ["Messaging:Transport"] = "RabbitMQ"
            });

        base.ConfigureWebApplicationBuilder(builder);
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment(Environments.Development);

        builder.ConfigureTestServices(services =>
        {
            TestJwtBearerConfiguration.Apply(services);

            services.RemoveAll<IEventIngestionService>();

            services.AddSingleton<IEventIngestionService>(
                new StubEventIngestionService());
        });
    }

    private sealed class StubEventIngestionService
        : IEventIngestionService
    {
        public Task<Guid> ReceiveEventAsync(
            string source,
            string severity,
            string message,
            CancellationToken cancellationToken = default)
        {
            return Task.FromResult(Guid.NewGuid());
        }
    }
}
