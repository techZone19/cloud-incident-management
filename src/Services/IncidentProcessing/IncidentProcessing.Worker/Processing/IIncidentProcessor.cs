using CloudIncidentManagement.Contracts.Events;

namespace IncidentProcessing.Worker.Processing;

public interface IIncidentProcessor
{
    Task ProcessAsync(
        IncidentCreatedEvent incidentEvent,
        CancellationToken cancellationToken);
}
