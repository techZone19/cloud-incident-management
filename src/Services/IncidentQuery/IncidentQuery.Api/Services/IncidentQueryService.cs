
using System.Text.Json;
using IncidentQuery.Api.Contracts;
using IncidentQuery.Api.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Distributed;
using Polly;
using Polly.CircuitBreaker;
using StackExchange.Redis;
using IncidentQuery.Api.Observability;

namespace IncidentQuery.Api.Services;

public sealed class IncidentQueryService(
    IncidentReadDbContext dbContext,
    IDistributedCache distributedCache,
    ILogger<IncidentQueryService> logger,
    ResiliencePipeline redisCachePipeline) : IIncidentQueryService
{
    private static readonly TimeSpan CacheDuration =
        TimeSpan.FromMinutes(5);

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
        var cacheKey = $"incident:{eventId}";

        // 1. Try Redis first.
        var (cachedIncident, cacheReadFailed) =
            await TryGetCachedIncidentAsync(
                cacheKey,
                eventId,
                cancellationToken);

        if (cachedIncident is not null)
        {
            return cachedIncident;
        }

        // 2. Retrieve from SQL Server.
        var databaseIncident = await dbContext.Incidents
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

        if (databaseIncident is null)
        {
            return null;
        }

        // 3. Populate Redis, unless the read already failed.
        if (!cacheReadFailed)
        {
            await TryCacheIncidentAsync(
                cacheKey,
                eventId,
                databaseIncident,
                cancellationToken);
        }

        return databaseIncident;
    }

    private async Task<(IncidentResponse? Incident, bool ReadFailed)>
        TryGetCachedIncidentAsync(
            string cacheKey,
            Guid eventId,
            CancellationToken cancellationToken)
    {
        string? cachedIncident;

        try
        {
            cachedIncident = await redisCachePipeline.ExecuteAsync(
                async token => await distributedCache.GetStringAsync(
                    cacheKey,
                    token),
                cancellationToken);
        }
        catch (RedisException exception)
        {
            IncidentCacheMetrics.CacheReadFailures.Add(1);

            logger.LogWarning(
                exception,
                "Redis read failed for incident {EventId}. Falling back to SQL.",
                eventId);

            return (null, true);
        }
        catch (BrokenCircuitException exception)
        {
            IncidentCacheMetrics.CacheReadFailures.Add(1);

            logger.LogWarning(
                exception,
                "Redis circuit is open. Falling back to SQL for incident {EventId}.",
                eventId);

            return (null, true);
        }

        if (cachedIncident is null)
        {
            IncidentCacheMetrics.CacheMisses.Add(1);
            return (null, false);
        }

        try
        {
            var incident = JsonSerializer.Deserialize<IncidentResponse>(
                cachedIncident);

            if (incident is not null)
            {
                IncidentCacheMetrics.CacheHits.Add(1);

                if (logger.IsEnabled(LogLevel.Debug))
                {
                    logger.LogDebug(
                        "Cache hit for incident {EventId}.",
                        eventId);
                }

                return (incident, false);
            }
        }
        catch (JsonException exception)
        {
            IncidentCacheMetrics.CacheDeserializationFailures.Add(1);

            logger.LogWarning(
                exception,
                "Invalid cached data for incident {EventId}.",
                eventId);
        }

        return (null, false);
    }


    private async Task TryCacheIncidentAsync(
        string cacheKey,
        Guid eventId,
        IncidentResponse incident,
        CancellationToken cancellationToken)
    {
        try
        {
            var serializedIncident = JsonSerializer.Serialize(incident);

            await redisCachePipeline.ExecuteAsync(
                async token =>
                    await distributedCache.SetStringAsync(
                        cacheKey,
                        serializedIncident,
                        new DistributedCacheEntryOptions
                        {
                            AbsoluteExpirationRelativeToNow = CacheDuration
                        },
                        token),
                cancellationToken);
        }
        catch (RedisException exception)
        {
            IncidentCacheMetrics.CacheWriteFailures.Add(1);

            logger.LogWarning(
                exception,
                "Redis write failed for incident {EventId}. Returning SQL result.",
                eventId);
        }
        catch (BrokenCircuitException exception)
        {
            if (logger.IsEnabled(LogLevel.Debug))
            {
                logger.LogDebug(
                    exception,
                    "Redis circuit is open. Skipping cache write for incident {EventId}.",
                    eventId);
            }
        }
    }

}
