using EventIngestion.Api.Contracts;
using EventIngestion.Api.Services;
using CloudIncidentManagement.Security.Authorization;

namespace EventIngestion.Api.Endpoints;

public static class EventEndpoints
{
    public static void MapEventEndpoints(this WebApplication app)
    {
        app.MapGroup("/api/events")
            .RequireAuthorization(IncidentPolicies.Write)
            .MapPost("", async (
                EventRequest request,
                IEventIngestionService eventService,
                CancellationToken cancellationToken) =>
            {
                if (string.IsNullOrWhiteSpace(request.Source) ||
                    string.IsNullOrWhiteSpace(request.Severity) ||
                    string.IsNullOrWhiteSpace(request.Message))
                {
                    return Results.BadRequest("Source, Severity and Message are required.");
                }

                var eventId = await eventService.ReceiveEventAsync(
                    request.Source,
                    request.Severity,
                    request.Message,
                    cancellationToken);

                return Results.Accepted(
                    value: new
                    {
                        EventId = eventId,
                        Status = "Received",
                        request.Source,
                        request.Severity,
                        request.Message
                    });
            });
    }
}
