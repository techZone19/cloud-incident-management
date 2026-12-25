using CloudIncidentManagement.Contracts.Events;
using MassTransit;

namespace EventIngestion.Api.Messaging;

public sealed class MassTransitEventPublisher : IEventPublisher
{
    private readonly IPublishEndpoint _publishEndpoint;
    private readonly ILogger<MassTransitEventPublisher> _logger;

    public MassTransitEventPublisher(
        IPublishEndpoint publishEndpoint,
        ILogger<MassTransitEventPublisher> logger)
    {
        _publishEndpoint = publishEndpoint;
        _logger = logger;
    }

    public async Task PublishAsync(
        IncidentCreatedEvent incidentEvent,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(incidentEvent);

        await _publishEndpoint.Publish(
            incidentEvent,
            context =>
            {
                context.MessageId = incidentEvent.EventId;
                context.CorrelationId = incidentEvent.EventId;
            },
            cancellationToken);

        if (_logger.IsEnabled(LogLevel.Information))
        {
            _logger.LogInformation(
                "Incident event {IncidentEventId} published.",
                incidentEvent.EventId);
        }
    }
}
