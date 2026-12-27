using OpenTelemetry.Metrics;

namespace IncidentQuery.Api.Observability.DependencyInjection;

public static class ObservabilityServiceCollectionExtensions
{
    public static IServiceCollection AddIncidentQueryObservability(
        this IServiceCollection services)
    {
        services.AddOpenTelemetry()
            .WithMetrics(metrics =>
            {
                metrics
                    .AddMeter("CloudIncidentManagement.IncidentQuery")
                    .AddPrometheusExporter();
            });

        return services;
    }
}
