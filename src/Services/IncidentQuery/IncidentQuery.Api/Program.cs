using IncidentQuery.Api.Data.DependencyInjection;
using IncidentQuery.Api.Endpoints;
using IncidentQuery.Api.Caching.DependencyInjection;
using IncidentQuery.Api.Resilience.DependencyInjection;
using IncidentQuery.Api.Observability.DependencyInjection;
using IncidentQuery.Api.Services.DependencyInjection;
using OpenTelemetry.Metrics;
using IncidentQuery.Api.HealthChecks;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Serilog;
using CloudIncidentManagement.Security.Authentication;

var builder = WebApplication.CreateBuilder(args);

builder.Host.UseSerilog((context, services, configuration) =>
{
    configuration
        .ReadFrom.Configuration(context.Configuration)
        .ReadFrom.Services(services);
});

// Register application and infrastructure modules
builder.Services
    .AddIncidentQueryDatabase(builder.Configuration)
    .AddIncidentQueryRedis(builder.Configuration)
    .AddIncidentQueryResilience()
    .AddIncidentQueryApplication()
    .AddIncidentQueryObservability();

builder.Services.AddHealthChecks()
    .AddCheck<SqlServerHealthCheck>(
        "sql-server",
        tags: ["ready"])
    .AddCheck<RedisHealthCheck>(
        "redis",
        tags: ["ready"]);

builder.Services.AddIncidentApiSecurity(
    builder.Configuration,
    builder.Environment);

var app = builder.Build();

app.UseAuthentication();
app.UseAuthorization();

app.MapHealthChecks("/health/live", new HealthCheckOptions
{
    Predicate = _ => false
}).AllowAnonymous();

app.MapHealthChecks("/health/ready", new HealthCheckOptions
{
    Predicate = check => check.Tags.Contains("ready"),
    ResultStatusCodes =
    {
        [HealthStatus.Healthy] = StatusCodes.Status200OK,
        [HealthStatus.Degraded] = StatusCodes.Status200OK,
        [HealthStatus.Unhealthy] = StatusCodes.Status503ServiceUnavailable
    }
}).AllowAnonymous();

// Application endpoints
app.MapIncidentEndpoints();

// Prometheus metrics endpoint
app.MapPrometheusScrapingEndpoint();

try
{
    await app.RunAsync();
}
finally
{
    await Log.CloseAndFlushAsync();
}
