
using System.Diagnostics.Metrics;

namespace IncidentQuery.Api.Observability;

public static class IncidentCacheMetrics
{
    private static readonly Meter Meter =
        new("CloudIncidentManagement.IncidentQuery");

    public static readonly Counter<long> CacheHits =
        Meter.CreateCounter<long>(
            "incident.cache.hits",
            description: "Number of successful Redis cache hits.");

    public static readonly Counter<long> CacheMisses =
        Meter.CreateCounter<long>(
            "incident.cache.misses",
            description: "Number of Redis cache misses.");

    public static readonly Counter<long> CacheReadFailures =
        Meter.CreateCounter<long>(
            "incident.cache.read.failures",
            description: "Number of Redis cache read failures.");

    public static readonly Counter<long> CacheWriteFailures =
        Meter.CreateCounter<long>(
            "incident.cache.write.failures",
            description: "Number of Redis cache write failures.");

    public static readonly Counter<long> CacheDeserializationFailures =
        Meter.CreateCounter<long>(
            "incident.cache.deserialization.failures",
            description: "Number of invalid cached payloads.");
}
