
using IncidentProcessing.Worker.Persistence.Entities;
using IncidentQuery.Api.Data;
using IncidentQuery.Api.Services;
using IncidentQuery.IntegrationTests.Infrastructure;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Logging.Abstractions;
using Polly;
using StackExchange.Redis;
using Microsoft.EntityFrameworkCore;

namespace IncidentQuery.IntegrationTests;

public sealed class IncidentQueryServiceIntegrationTests :
    IClassFixture<IncidentQueryIntegrationFixture>,
    IClassFixture<RedisCacheFixture>
{
    private readonly IncidentQueryIntegrationFixture _sqlFixture;
    private readonly RedisCacheFixture _redisFixture;

    public IncidentQueryServiceIntegrationTests(
        IncidentQueryIntegrationFixture sqlFixture,
        RedisCacheFixture redisFixture)
    {
        _sqlFixture = sqlFixture;
        _redisFixture = redisFixture;
    }

    [Fact]
    public async Task GetIncidentByEventIdAsync_ShouldPopulateAndReadFromRedisCache()
    {
        var eventId = Guid.NewGuid();

        await _redisFixture.Cache.RemoveAsync($"incident:{eventId}");

        var incident = CreateIncident(eventId);

        await using (var writeDb = _sqlFixture.CreateWriteDbContext())
        {
            writeDb.Incidents.Add(incident);
            await writeDb.SaveChangesAsync();
        }

        try
        {
            await using var readDb = _sqlFixture.CreateReadDbContext();

            var service = CreateQueryService(
                readDb,
                _redisFixture.Cache);

            // First request: SQL lookup and Redis cache population.
            var firstResult = await service.GetIncidentByEventIdAsync(
                eventId,
                CancellationToken.None);

            Assert.NotNull(firstResult);
            Assert.Equal(eventId, firstResult.EventId);
            Assert.Equal(incident.Message, firstResult.Message);

            var cachedValue = await _redisFixture.Cache.GetStringAsync(
                $"incident:{eventId}");

            Assert.NotNull(cachedValue);

            // Remove the SQL record. The next request must use Redis.
            await using (var writeDb = _sqlFixture.CreateWriteDbContext())
            {
                var persistedIncident = await writeDb.Incidents
                    .SingleAsync(item => item.EventId == eventId);

                writeDb.Incidents.Remove(persistedIncident);
                await writeDb.SaveChangesAsync();
            }

            var secondResult = await service.GetIncidentByEventIdAsync(
                eventId,
                CancellationToken.None);

            Assert.NotNull(secondResult);
            Assert.Equal(firstResult, secondResult);
        }
        finally
        {
            await _redisFixture.Cache.RemoveAsync($"incident:{eventId}");
        }
    }

    [Fact]
    public async Task GetIncidentByEventIdAsync_ShouldFallBackToSqlWhenRedisFails()
    {
        var eventId = Guid.NewGuid();
        var incident = CreateIncident(eventId);

        await using (var writeDb = _sqlFixture.CreateWriteDbContext())
        {
            writeDb.Incidents.Add(incident);
            await writeDb.SaveChangesAsync();
        }

        await using var readDb = _sqlFixture.CreateReadDbContext();

        var unavailableRedisCache = new UnavailableRedisCache();

        var service = CreateQueryService(
            readDb,
            unavailableRedisCache);

        var result = await service.GetIncidentByEventIdAsync(
            eventId,
            CancellationToken.None);

        Assert.NotNull(result);
        Assert.Equal(eventId, result.EventId);
        Assert.Equal(incident.Message, result.Message);
    }

    [Fact]
    public async Task GetIncidentByEventIdAsync_ShouldReturnNullWhenIncidentDoesNotExist()
    {
        var eventId = Guid.NewGuid();

        await using var readDb = _sqlFixture.CreateReadDbContext();

        var service = CreateQueryService(
            readDb,
            _redisFixture.Cache);

        var result = await service.GetIncidentByEventIdAsync(
            eventId,
            CancellationToken.None);

        Assert.Null(result);
    }

    private static IncidentQueryService CreateQueryService(
        IncidentReadDbContext dbContext,
        IDistributedCache cache)
    {
        return new IncidentQueryService(
            dbContext,
            cache,
            NullLogger<IncidentQueryService>.Instance,
            new ResiliencePipelineBuilder().Build());
    }

    private static Incident CreateIncident(Guid eventId)
    {
        return new Incident
        {
            Id = Guid.NewGuid(),
            EventId = eventId,
            Source = "IntegrationTest",
            Severity = "Warning",
            Message = $"Integration test incident {eventId}",
            OccurredAtUtc = DateTimeOffset.UtcNow
        };
    }

    private sealed class UnavailableRedisCache : IDistributedCache
    {
        private static RedisException CreateException() =>
            new("Simulated Redis connection failure.");

        public byte[]? Get(string key) =>
            throw CreateException();

        public Task<byte[]?> GetAsync(
            string key,
            CancellationToken token = default) =>
            Task.FromException<byte[]?>(CreateException());

        public void Set(
            string key,
            byte[] value,
            DistributedCacheEntryOptions options) =>
            throw CreateException();

        public Task SetAsync(
            string key,
            byte[] value,
            DistributedCacheEntryOptions options,
            CancellationToken token = default) =>
            Task.FromException(CreateException());

        public void Refresh(string key) =>
            throw CreateException();

        public Task RefreshAsync(
            string key,
            CancellationToken token = default) =>
            Task.FromException(CreateException());

        public void Remove(string key) =>
            throw CreateException();

        public Task RemoveAsync(
            string key,
            CancellationToken token = default) =>
            Task.FromException(CreateException());
    }
}
