using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace IncidentQuery.Api.HealthChecks;

public sealed class RedisHealthCheck(
    IDistributedCache cache) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context,
        CancellationToken cancellationToken = default)
    {
        try
        {
            await cache.GetAsync(
                "__health_check__",
                cancellationToken);

            return HealthCheckResult.Healthy("Redis is available.");
        }
        catch (OperationCanceledException)
              when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            return HealthCheckResult.Degraded(
                "Redis is unavailable. SQL fallback remains available.",
                exception);
        }
    }
}
