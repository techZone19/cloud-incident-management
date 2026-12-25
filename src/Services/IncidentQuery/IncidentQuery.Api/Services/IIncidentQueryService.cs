using IncidentQuery.Api.Contracts;

namespace IncidentQuery.Api.Services;

public interface IIncidentQueryService
{
    Task<PagedResponse<IncidentResponse>> GetIncidentsAsync(
        int page,
        int pageSize,
        string? severity,
        CancellationToken cancellationToken);

    Task<IncidentResponse?> GetIncidentByEventIdAsync(
        Guid eventId,
        CancellationToken cancellationToken);
}
