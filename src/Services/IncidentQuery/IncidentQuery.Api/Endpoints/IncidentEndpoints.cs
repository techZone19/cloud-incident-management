using IncidentQuery.Api.Services;
using CloudIncidentManagement.Security.Authorization;

namespace IncidentQuery.Api.Endpoints;

public static class IncidentEndpoints
{
    public static IEndpointRouteBuilder MapIncidentEndpoints(
        this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/incidents")
            .RequireAuthorization(IncidentPolicies.Read);

        group.MapGet("", GetIncidentsAsync);
        group.MapGet("/{eventId:guid}", GetIncidentByEventIdAsync);

        return app;
    }

    private static async Task<IResult> GetIncidentsAsync(
        int? page,
        int? pageSize,
        string? severity,
        IIncidentQueryService queryService,
        CancellationToken cancellationToken)
    {
        var requestedPage = page ?? 1;
        var requestedPageSize = pageSize ?? 20;

        if (requestedPage < 1)
        {
            return Results.BadRequest(
                "Page must be greater than or equal to 1.");
        }

        if (requestedPageSize is < 1 or > 100)
        {
            return Results.BadRequest(
                "PageSize must be between 1 and 100.");
        }

        var skip = ((long)requestedPage - 1) * requestedPageSize;

        if (skip > int.MaxValue)
        {
            return Results.BadRequest(
                "The requested page is too large.");
        }

        var result = await queryService.GetIncidentsAsync(
            requestedPage,
            requestedPageSize,
            severity,
            cancellationToken);

        return Results.Ok(result);
    }

    private static async Task<IResult> GetIncidentByEventIdAsync(
        Guid eventId,
        IIncidentQueryService queryService,
        CancellationToken cancellationToken)
    {
        var incident = await queryService.GetIncidentByEventIdAsync(
            eventId,
            cancellationToken);

        return incident is null
            ? Results.NotFound()
            : Results.Ok(incident);
    }
}
