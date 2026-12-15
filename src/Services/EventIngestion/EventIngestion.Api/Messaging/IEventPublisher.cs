using EventIngestion.Api.Contracts;

namespace EventIngestion.Api.Messaging;

public interface IEventPublisher
{
    Task PublishAsync(
        IncidentCreatedEvent incidentEvent,
        CancellationToken cancellationToken = default);
}
