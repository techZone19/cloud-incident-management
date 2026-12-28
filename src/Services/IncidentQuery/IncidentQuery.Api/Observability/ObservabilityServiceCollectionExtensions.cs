using OpenTelemetry.Metrics;
using OpenTelemetry.Trace;

namespace IncidentQuery.Api.Observability.DependencyInjection;

public static class ObservabilityServiceCollectionExtensions
{
    public static IServiceCollection AddIncidentQueryObservability(
        this IServiceCollection services)
    {
        services.AddOpenTelemetry()
            .WithTracing(tracing => tracing
                .AddSource("Microsoft.AspNetCore"))
            .WithMetrics(metrics =>
            {
                metrics
                    .AddMeter("CloudIncidentManagement.IncidentQuery")
                    .AddPrometheusExporter();
            });

        return services;
    }
}
