using IncidentQuery.Api.Contracts;
using IncidentQuery.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace IncidentQuery.Api.Services;

public sealed class IncidentQueryService(
    IncidentReadDbContext dbContext) : IIncidentQueryService
{
    public async Task<PagedResponse<IncidentResponse>> GetIncidentsAsync(
        int page,
        int pageSize,
        string? severity,
        CancellationToken cancellationToken)
    {
        var query = dbContext.Incidents.AsNoTracking();

        if (!string.IsNullOrWhiteSpace(severity))
        {
            var normalizedSeverity = severity.Trim();

            query = query.Where(
                incident => incident.Severity == normalizedSeverity);
        }

        var totalCount = await query.CountAsync(cancellationToken);

        var incidents = await query
            .OrderByDescending(incident => incident.OccurredAtUtc)
            .ThenByDescending(incident => incident.EventId)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(incident => new IncidentResponse(
                incident.Id,
                incident.EventId,
                incident.Source,
                incident.Severity,
                incident.Message,
                incident.OccurredAtUtc))
            .ToListAsync(cancellationToken);

        var totalPages = (int)Math.Ceiling(
            totalCount / (double)pageSize);

        return new PagedResponse<IncidentResponse>(
            incidents,
            page,
            pageSize,
            totalCount,
            totalPages);
    }

    public async Task<IncidentResponse?> GetIncidentByEventIdAsync(
        Guid eventId,
        CancellationToken cancellationToken)
    {
        return await dbContext.Incidents
            .AsNoTracking()
            .Where(incident => incident.EventId == eventId)
            .Select(incident => new IncidentResponse(
                incident.Id,
                incident.EventId,
                incident.Source,
                incident.Severity,
                incident.Message,
                incident.OccurredAtUtc))
            .FirstOrDefaultAsync(cancellationToken);
    }
}
