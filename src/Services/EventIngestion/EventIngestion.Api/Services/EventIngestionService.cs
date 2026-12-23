using CloudIncidentManagement.Contracts.Events;
using EventIngestion.Api.Messaging;

namespace EventIngestion.Api.Services;

public sealed class EventIngestionService(
    ILogger<EventIngestionService> logger,
    IEventPublisher eventPublisher)
    : IEventIngestionService
{
    public async Task<Guid> ReceiveEventAsync(
        string source,
        string severity,
        string message,
        CancellationToken cancellationToken = default)
    {
        var incidentEvent = new IncidentCreatedEvent(
            Guid.NewGuid(),
            source,
            severity,
            message,
            DateTimeOffset.UtcNow);

        await eventPublisher.PublishAsync(
            incidentEvent,
            cancellationToken);

        logger.LogInformation(
            "Event {IncidentEventId} received from {Source} with severity {Severity}",
            incidentEvent.EventId,
            source,
            severity);

        return incidentEvent.EventId;
    }
}
