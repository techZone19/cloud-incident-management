
using System.Text;
using System.Text.Json;
using IncidentQuery.Api.Contracts;
using IncidentQuery.Api.Data;
using IncidentQuery.Api.Observability;
using IncidentQuery.Api.Resilience.DependencyInjection;
using IncidentQuery.Api.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Polly;
using Polly.CircuitBreaker;
using StackExchange.Redis;
using System.Diagnostics.Metrics;

namespace IncidentQuery.UnitTests;

public sealed class IncidentQueryServiceTests
{
    [Fact]
    public async Task GetIncidentsAsync_ShouldReturnIncidentsInDescendingOrderWithPagination()
    {
        await using var dbContext = CreateDbContext();

        var now = DateTimeOffset.UtcNow;

        var older = CreateIncident(Guid.NewGuid(), "Low", now.AddHours(-3));
        var middle = CreateIncident(Guid.NewGuid(), "Medium", now.AddHours(-2));
        var newest = CreateIncident(Guid.NewGuid(), "High", now.AddHours(-1));

        dbContext.Incidents.AddRange(older, middle, newest);
        await dbContext.SaveChangesAsync();

        var service = CreateService(dbContext);

        var firstPage = await service.GetIncidentsAsync(
            1, 2, null, CancellationToken.None);

        Assert.Equal(3, firstPage.TotalCount);
        Assert.Equal(2, firstPage.TotalPages);
        Assert.Equal(1, firstPage.Page);
        Assert.Equal(2, firstPage.PageSize);

        Assert.Equal(
            new[] { newest.EventId, middle.EventId },
            firstPage.Items.Select(item => item.EventId));

        var secondPage = await service.GetIncidentsAsync(
            2, 2, null, CancellationToken.None);

        Assert.Single(secondPage.Items);
        Assert.Equal(older.EventId, secondPage.Items[0].EventId);
    }

    [Fact]
    public async Task GetIncidentsAsync_ShouldFilterBySeverity()
    {
        await using var dbContext = CreateDbContext();

        dbContext.Incidents.AddRange(
            CreateIncident(Guid.NewGuid(), "High", DateTimeOffset.UtcNow),
            CreateIncident(Guid.NewGuid(), "Low", DateTimeOffset.UtcNow),
            CreateIncident(Guid.NewGuid(), "High", DateTimeOffset.UtcNow));

        await dbContext.SaveChangesAsync();

        var service = CreateService(dbContext);

        var result = await service.GetIncidentsAsync(
            1, 10, " High ", CancellationToken.None);

        Assert.Equal(2, result.TotalCount);
        Assert.All(result.Items, item => Assert.Equal("High", item.Severity));
    }

    [Fact]
    public async Task GetIncidentByEventIdAsync_ShouldReturnMatchingIncident()
    {
        await using var dbContext = CreateDbContext();

        var eventId = Guid.NewGuid();
        var incident = CreateIncident(
            eventId, "Critical", DateTimeOffset.UtcNow);

        dbContext.Incidents.Add(incident);
        await dbContext.SaveChangesAsync();

        var service = CreateService(dbContext);

        var result = await service.GetIncidentByEventIdAsync(
            eventId, CancellationToken.None);

        Assert.NotNull(result);
        Assert.Equal(eventId, result.EventId);
        Assert.Equal("Critical", result.Severity);
        Assert.Equal(incident.Source, result.Source);
    }

    [Fact]
    public async Task GetIncidentByEventIdAsync_ShouldReturnNullWhenIncidentDoesNotExist()
    {
        await using var dbContext = CreateDbContext();

        var service = CreateService(dbContext);

        var result = await service.GetIncidentByEventIdAsync(
            Guid.NewGuid(), CancellationToken.None);

        Assert.Null(result);
    }

    [Fact]
    public async Task GetIncidentByEventIdAsync_ShouldReturnCachedIncidentAndIncrementHitMetric()
    {
        await using var dbContext = CreateDbContext();

        var eventId = Guid.NewGuid();
        var expected = CreateResponse(eventId);
        var cache = new FakeDistributedCache();

        cache.SetString(
            $"incident:{eventId}",
            JsonSerializer.Serialize(expected));

        using var listener = ListenForMetric(
            "incident.cache.hits", out var measurement);

        var service = CreateService(dbContext, cache);

        var result = await service.GetIncidentByEventIdAsync(
            eventId, CancellationToken.None);

        Assert.NotNull(result);
        Assert.Equal(expected.EventId, result.EventId);
        Assert.Equal(1, measurement.Value);
        Assert.Equal(1, cache.GetCallCount);
        Assert.Equal(0, cache.SetCallCount);
    }

    [Fact]
    public async Task GetIncidentByEventIdAsync_ShouldQuerySqlAndPopulateCacheOnMiss()
    {
        await using var dbContext = CreateDbContext();

        var eventId = Guid.NewGuid();

        dbContext.Incidents.Add(
            CreateIncident(eventId, "High", DateTimeOffset.UtcNow));

        await dbContext.SaveChangesAsync();

        var cache = new FakeDistributedCache();

        using var listener = ListenForMetric(
            "incident.cache.misses", out var measurement);

        var service = CreateService(dbContext, cache);

        var result = await service.GetIncidentByEventIdAsync(
            eventId, CancellationToken.None);

        Assert.NotNull(result);
        Assert.Equal(eventId, result.EventId);
        Assert.Equal(1, measurement.Value);
        Assert.Equal(1, cache.GetCallCount);
        Assert.Equal(1, cache.SetCallCount);
        Assert.NotNull(cache.GetStoredValue($"incident:{eventId}"));
    }

    [Fact]
    public async Task GetIncidentByEventIdAsync_ShouldFallbackToSqlWhenRedisReadFails()
    {
        await using var dbContext = CreateDbContext();

        var eventId = Guid.NewGuid();

        dbContext.Incidents.Add(
            CreateIncident(eventId, "Critical", DateTimeOffset.UtcNow));

        await dbContext.SaveChangesAsync();

        var cache = new FakeDistributedCache
        {
            ReadException = CreateRedisException()
        };

        using var listener = ListenForMetric(
            "incident.cache.read.failures", out var measurement);

        var service = CreateService(dbContext, cache);

        var result = await service.GetIncidentByEventIdAsync(
            eventId, CancellationToken.None);

        Assert.NotNull(result);
        Assert.Equal(eventId, result.EventId);
        Assert.Equal(1, measurement.Value);
        Assert.Equal(0, cache.SetCallCount);
    }

    [Fact]
    public async Task GetIncidentByEventIdAsync_ShouldReturnSqlResultWhenRedisWriteFails()
    {
        await using var dbContext = CreateDbContext();

        var eventId = Guid.NewGuid();

        dbContext.Incidents.Add(
            CreateIncident(eventId, "High", DateTimeOffset.UtcNow));

        await dbContext.SaveChangesAsync();

        var cache = new FakeDistributedCache
        {
            WriteException = CreateRedisException()
        };

        using var listener = ListenForMetric(
            "incident.cache.write.failures", out var measurement);

        var service = CreateService(dbContext, cache);

        var result = await service.GetIncidentByEventIdAsync(
            eventId, CancellationToken.None);

        Assert.NotNull(result);
        Assert.Equal(eventId, result.EventId);
        Assert.Equal(1, measurement.Value);
        Assert.Equal(1, cache.SetCallCount);
    }

    [Fact]
    public async Task GetIncidentByEventIdAsync_ShouldFallbackToSqlWhenCachedJsonIsInvalid()
    {
        await using var dbContext = CreateDbContext();

        var eventId = Guid.NewGuid();

        dbContext.Incidents.Add(
            CreateIncident(eventId, "Medium", DateTimeOffset.UtcNow));

        await dbContext.SaveChangesAsync();

        var cache = new FakeDistributedCache();

        cache.SetString($"incident:{eventId}", "{ invalid-json }");

        using var listener = ListenForMetric(
            "incident.cache.deserialization.failures", out var measurement);

        var service = CreateService(dbContext, cache);

        var result = await service.GetIncidentByEventIdAsync(
            eventId, CancellationToken.None);

        Assert.NotNull(result);
        Assert.Equal(eventId, result.EventId);
        Assert.Equal(1, measurement.Value);
        Assert.Equal(1, cache.SetCallCount);
    }

    [Fact]
    public async Task CircuitBreaker_ShouldRemainClosedBelowFailureThreshold()
    {
        using var provider = CreateResilienceServiceProvider();
        var pipeline = provider.GetRequiredService<ResiliencePipeline>();

        // One failure followed by four successes.
        // Throughput reaches five, but the failure ratio is only 20%.
        await Assert.ThrowsAsync<RedisConnectionException>(
            () => ExecuteRedisFailureAsync(pipeline));

        for (var i = 0; i < 4; i++)
        {
            await ExecuteSuccessfulOperationAsync(pipeline);
        }

        // A second failure brings the ratio to 2/6 (33.3%).
        await Assert.ThrowsAsync<RedisConnectionException>(
            () => ExecuteRedisFailureAsync(pipeline));

        // The circuit must remain closed.
        await ExecuteSuccessfulOperationAsync(pipeline);
    }

    [Fact]
    public async Task CircuitBreaker_ShouldOpenWhenFailureThresholdIsReached()
    {
        using var provider = CreateResilienceServiceProvider();
        var pipeline = provider.GetRequiredService<ResiliencePipeline>();

        // Three failures followed by two successes.
        for (var i = 0; i < 3; i++)
        {
            await Assert.ThrowsAsync<RedisConnectionException>(
                () => ExecuteRedisFailureAsync(pipeline));
        }

        await ExecuteSuccessfulOperationAsync(pipeline);
        await ExecuteSuccessfulOperationAsync(pipeline);

        // A fourth failure brings the ratio to 4/6 (66.7%).
        await Assert.ThrowsAsync<RedisConnectionException>(
            () => ExecuteRedisFailureAsync(pipeline));

        // The next operation must be rejected because the circuit is open.
        await Assert.ThrowsAsync<BrokenCircuitException>(
            () => ExecuteSuccessfulOperationAsync(pipeline));
    }

    [Fact]
    public async Task CircuitBreaker_ShouldAllowSqlFallbackWhenCircuitIsOpen()
    {
        await using var dbContext = CreateDbContext();

        var eventId = Guid.NewGuid();

        dbContext.Incidents.Add(
            CreateIncident(eventId, "Critical", DateTimeOffset.UtcNow));

        await dbContext.SaveChangesAsync();

        using var provider = CreateResilienceServiceProvider();
        var pipeline = provider.GetRequiredService<ResiliencePipeline>();

        await OpenCircuitAsync(pipeline);

        var cache = new FakeDistributedCache();

        using var listener = ListenForMetric(
            "incident.cache.read.failures", out var measurement);

        var service = CreateService(dbContext, cache, pipeline);

        var result = await service.GetIncidentByEventIdAsync(
            eventId, CancellationToken.None);

        Assert.NotNull(result);
        Assert.Equal(eventId, result.EventId);
        Assert.Equal(1, measurement.Value);
        Assert.Equal(0, cache.GetCallCount);
        Assert.Equal(0, cache.SetCallCount);
    }

    [Fact]
    public async Task CircuitBreaker_ShouldNotOpenForUnrelatedExceptions()
    {
        using var provider = CreateResilienceServiceProvider();
        var pipeline = provider.GetRequiredService<ResiliencePipeline>();

        await Assert.ThrowsAsync<InvalidOperationException>(
            async () =>
                await pipeline.ExecuteAsync<int>(
                    _ => ValueTask.FromException<int>(
                        new InvalidOperationException("Unrelated failure.")),
                    CancellationToken.None));

        await ExecuteSuccessfulOperationAsync(pipeline);
    }

    private static IncidentQueryService CreateService(
        IncidentReadDbContext dbContext,
        FakeDistributedCache? cache = null,
        ResiliencePipeline? pipeline = null)
    {
        return new IncidentQueryService(
            dbContext,
            cache ?? new FakeDistributedCache(),
            NullLogger<IncidentQueryService>.Instance,
            pipeline ?? new ResiliencePipelineBuilder().Build());
    }

    private static ServiceProvider CreateResilienceServiceProvider()
    {
        var services = new ServiceCollection();

        services.AddLogging();
        services.AddIncidentQueryResilience();

        return services.BuildServiceProvider();
    }

    private static async Task ExecuteRedisFailureAsync(
        ResiliencePipeline pipeline)
    {
        await pipeline.ExecuteAsync<int>(
            _ => ValueTask.FromException<int>(CreateRedisException()),
            CancellationToken.None);
    }

    private static async Task ExecuteSuccessfulOperationAsync(
        ResiliencePipeline pipeline)
    {
        await pipeline.ExecuteAsync<int>(
            _ => ValueTask.FromResult(1),
            CancellationToken.None);
    }

    private static async Task OpenCircuitAsync(
        ResiliencePipeline pipeline)
    {
        for (var i = 0; i < 3; i++)
        {
            await Assert.ThrowsAsync<RedisConnectionException>(
                () => ExecuteRedisFailureAsync(pipeline));
        }

        await ExecuteSuccessfulOperationAsync(pipeline);
        await ExecuteSuccessfulOperationAsync(pipeline);

        await Assert.ThrowsAsync<RedisConnectionException>(
            () => ExecuteRedisFailureAsync(pipeline));

        await Assert.ThrowsAsync<BrokenCircuitException>(
            () => ExecuteSuccessfulOperationAsync(pipeline));
    }

    private static RedisConnectionException CreateRedisException()
    {
        return new RedisConnectionException(
            ConnectionFailureType.UnableToConnect,
            "Simulated Redis connection failure.");
    }

    private static MeterListener ListenForMetric(
        string metricName,
        out MeasurementCounter measurement)
    {
        var counter = new MeasurementCounter();
        measurement = counter;

        var listener = new MeterListener();

        listener.SetMeasurementEventCallback<long>(
            (_, value, _, _) => counter.Add(value));

        listener.Start();

        var instrument = metricName switch
        {
            "incident.cache.hits" => IncidentCacheMetrics.CacheHits,
            "incident.cache.misses" => IncidentCacheMetrics.CacheMisses,
            "incident.cache.read.failures" => IncidentCacheMetrics.CacheReadFailures,
            "incident.cache.write.failures" => IncidentCacheMetrics.CacheWriteFailures,
            "incident.cache.deserialization.failures" =>
                IncidentCacheMetrics.CacheDeserializationFailures,

            _ => throw new ArgumentOutOfRangeException(
                nameof(metricName),
                metricName,
                "Unknown cache metric.")
        };

        listener.EnableMeasurementEvents(instrument);

        return listener;
    }

    private static IncidentReadDbContext CreateDbContext()
    {
        var options = new DbContextOptionsBuilder<IncidentReadDbContext>()
            .UseInMemoryDatabase($"IncidentQueryTests-{Guid.NewGuid():N}")
            .Options;

        return new IncidentReadDbContext(options);
    }

    private static IncidentReadModel CreateIncident(
        Guid eventId,
        string severity,
        DateTimeOffset occurredAtUtc)
    {
        return new IncidentReadModel
        {
            Id = Guid.NewGuid(),
            EventId = eventId,
            Source = "payment-service",
            Severity = severity,
            Message = $"Test incident - {severity}",
            OccurredAtUtc = occurredAtUtc
        };
    }

    private static IncidentResponse CreateResponse(Guid eventId)
    {
        return new IncidentResponse(
            Guid.NewGuid(),
            eventId,
            "payment-service",
            "Critical",
            "Cached test incident",
            DateTimeOffset.UtcNow);
    }

    private sealed class MeasurementCounter
    {
        private long _value;

        public long Value => Interlocked.Read(ref _value);

        public void Add(long value)
        {
            Interlocked.Add(ref _value, value);
        }
    }

    private sealed class FakeDistributedCache : IDistributedCache
    {
        private readonly Dictionary<string, byte[]> _entries = new();

        public Exception? ReadException { get; init; }

        public Exception? WriteException { get; init; }

        public int GetCallCount { get; private set; }

        public int SetCallCount { get; private set; }

        public byte[]? Get(string key)
        {
            GetCallCount++;

            if (ReadException is not null)
            {
                throw ReadException;
            }

            return _entries.TryGetValue(key, out var value)
                ? value
                : null;
        }

        public Task<byte[]?> GetAsync(
            string key,
            CancellationToken token = default)
        {
            token.ThrowIfCancellationRequested();

            return Task.FromResult(Get(key));
        }

        public void Set(
            string key,
            byte[] value,
            DistributedCacheEntryOptions options)
        {
            SetCallCount++;

            if (WriteException is not null)
            {
                throw WriteException;
            }

            _entries[key] = value;
        }

        public Task SetAsync(
            string key,
            byte[] value,
            DistributedCacheEntryOptions options,
            CancellationToken token = default)
        {
            token.ThrowIfCancellationRequested();

            Set(key, value, options);

            return Task.CompletedTask;
        }

        public void Refresh(string key)
        {
        }

        public Task RefreshAsync(
            string key,
            CancellationToken token = default)
        {
            return Task.CompletedTask;
        }

        public void Remove(string key)
        {
            _entries.Remove(key);
        }

        public Task RemoveAsync(
            string key,
            CancellationToken token = default)
        {
            _entries.Remove(key);
            return Task.CompletedTask;
        }

        public void SetString(string key, string value)
        {
            _entries[key] = Encoding.UTF8.GetBytes(value);
        }

        public string? GetStoredValue(string key)
        {
            return _entries.TryGetValue(key, out var value)
                ? Encoding.UTF8.GetString(value)
                : null;
        }
    }
}
