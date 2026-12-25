
using CloudIncidentManagement.Contracts.Events;
using IncidentProcessing.Worker.Processing;
using MassTransit;

namespace IncidentProcessing.Worker.Messaging;

public sealed class IncidentCreatedConsumer(
    IIncidentProcessor incidentProcessor,
    ILogger<IncidentCreatedConsumer> logger)
    : IConsumer<IncidentCreatedEvent>
{
    public async Task Consume(
        ConsumeContext<IncidentCreatedEvent> context)
    {
        var incidentEvent = context.Message;

        Validate(incidentEvent);

        await incidentProcessor.ProcessAsync(
            incidentEvent,
            context.CancellationToken);

        if (logger.IsEnabled(LogLevel.Information))
        {
            logger.LogInformation(
                "Incident event {IncidentEventId} processed successfully.",
                incidentEvent.EventId);
        }
    }

    private static void Validate(IncidentCreatedEvent incidentEvent)
    {
        ArgumentNullException.ThrowIfNull(incidentEvent);

        if (incidentEvent.EventId == Guid.Empty ||
            string.IsNullOrWhiteSpace(incidentEvent.Source) ||
            string.IsNullOrWhiteSpace(incidentEvent.Severity) ||
            string.IsNullOrWhiteSpace(incidentEvent.Message) ||
            incidentEvent.OccurredAtUtc == default)
        {
            throw new InvalidDataException(
                "The incident event contains invalid or missing fields.");
        }
    }
}
