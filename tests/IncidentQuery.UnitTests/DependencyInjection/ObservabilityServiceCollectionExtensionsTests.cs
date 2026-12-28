
using IncidentQuery.Api.Observability.DependencyInjection;
using Microsoft.Extensions.DependencyInjection;
using OpenTelemetry.Metrics;
using OpenTelemetry.Trace;

namespace IncidentQuery.UnitTests.DependencyInjection;

public sealed class ObservabilityServiceCollectionExtensionsTests
{
    [Fact]
    public void AddIncidentQueryObservability_RegistersTracingAndMetrics()
    {
        var services = new ServiceCollection();
        services.AddLogging();

        var result = services.AddIncidentQueryObservability();

        Assert.Same(services, result);

        using var provider = services.BuildServiceProvider();

        Assert.NotNull(provider.GetRequiredService<TracerProvider>());
        Assert.NotNull(provider.GetRequiredService<MeterProvider>());
    }
}
