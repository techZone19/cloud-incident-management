using IncidentProcessing.Worker.Processing;
using MassTransit;

namespace IncidentProcessing.Worker.Messaging;

public static class IncidentProcessingEndpointExtensions
{
    public static void ConfigureIncidentProcessing(
        this IReceiveEndpointConfigurator endpoint,
        IBusRegistrationContext context,
        ushort prefetchCount)
    {
        endpoint.PrefetchCount = prefetchCount;

        endpoint.UseCircuitBreaker(cb =>
        {
            cb.TrackingPeriod = TimeSpan.FromMinutes(1);
            cb.TripThreshold = 15;
            cb.ActiveThreshold = 10;
            cb.ResetInterval = TimeSpan.FromMinutes(5);

            cb.Handle<TransientIncidentProcessingException>();
        });

        endpoint.UseMessageRetry(retry =>
        {
            retry.Handle<TransientIncidentProcessingException>();

            retry.Intervals(
                TimeSpan.FromSeconds(1),
                TimeSpan.FromSeconds(2));
        });

        endpoint.ConfigureConsumer<IncidentCreatedConsumer>(context);
    }
}
