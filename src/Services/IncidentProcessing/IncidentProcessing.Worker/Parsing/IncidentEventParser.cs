using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using CloudIncidentManagement.Contracts.Events;

namespace IncidentProcessing.Worker.Parsing;

public static class IncidentEventParser
{
    private static readonly JsonSerializerOptions SerializerOptions =
        new(JsonSerializerDefaults.Web)
        {
            RespectRequiredConstructorParameters = true,
            RespectNullableAnnotations = true
        };

    public static bool TryParse(
        ReadOnlyMemory<byte> payload,
        [NotNullWhen(true)] out IncidentCreatedEvent? incidentEvent,
        [NotNullWhen(false)] out string? failureReason)
    {
        try
        {
            incidentEvent = JsonSerializer.Deserialize<IncidentCreatedEvent>(
                payload.Span,
                SerializerOptions);
        }
        catch (JsonException)
        {
            incidentEvent = null;
            failureReason = "The message is not valid incident event JSON.";
            return false;
        }

        if (incidentEvent is null)
        {
            failureReason = "The JSON payload does not contain an incident event.";
            return false;
        }

        if (incidentEvent.EventId == Guid.Empty)
        {
            incidentEvent = null;
            failureReason = "The incident event ID is missing or empty.";
            return false;
        }

        if (string.IsNullOrWhiteSpace(incidentEvent.Source))
        {
            incidentEvent = null;
            failureReason = "The incident event source is required.";
            return false;
        }

        if (string.IsNullOrWhiteSpace(incidentEvent.Severity))
        {
            incidentEvent = null;
            failureReason = "The incident event severity is required.";
            return false;
        }

        if (string.IsNullOrWhiteSpace(incidentEvent.Message))
        {
            incidentEvent = null;
            failureReason = "The incident event message is required.";
            return false;
        }

        if (incidentEvent.OccurredAtUtc == default)
        {
            incidentEvent = null;
            failureReason = "The incident event occurrence timestamp is required.";
            return false;
        }

        failureReason = null;
        return true;
    }
}
