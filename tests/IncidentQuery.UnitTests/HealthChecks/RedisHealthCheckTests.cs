using IncidentQuery.Api.HealthChecks;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace IncidentQuery.UnitTests.HealthChecks;

public class RedisHealthCheckTests
{
    [Fact]
    public async Task CheckHealthAsync_ShouldReturnHealthy_WhenRedisIsAvailable()
    {
        var cache = new FakeDistributedCache();
        var check = new RedisHealthCheck(cache);

        var result = await check.CheckHealthAsync(CreateContext());

        Assert.Equal(HealthStatus.Healthy, result.Status);
    }

    [Fact]
    public async Task CheckHealthAsync_ShouldReturnDegraded_WhenRedisFails()
    {
        var cache = new FakeDistributedCache(shouldFail: true);
        var check = new RedisHealthCheck(cache);

        var result = await check.CheckHealthAsync(CreateContext());

        Assert.Equal(HealthStatus.Degraded, result.Status);
    }

    private static HealthCheckContext CreateContext()
    {
        return new HealthCheckContext
        {
            Registration = new HealthCheckRegistration(
                "redis",
                new RedisHealthCheck(new FakeDistributedCache()),
                HealthStatus.Unhealthy,
                [])
        };
    }

    private sealed class FakeDistributedCache(bool shouldFail = false)
        : IDistributedCache
    {
        public byte[]? Get(string key) => null;

        public Task<byte[]?> GetAsync(
            string key,
            CancellationToken token = default)
        {
            if (shouldFail)
                throw new InvalidOperationException("Redis unavailable.");

            return Task.FromResult<byte[]?>(null);
        }

        public void Refresh(string key) { }

        public Task RefreshAsync(
            string key,
            CancellationToken token = default) => Task.CompletedTask;

        public void Remove(string key) { }

        public Task RemoveAsync(
            string key,
            CancellationToken token = default) => Task.CompletedTask;

        public void Set(
            string key,
            byte[] value,
            DistributedCacheEntryOptions options)
        { }

        public Task SetAsync(
            string key,
            byte[] value,
            DistributedCacheEntryOptions options,
            CancellationToken token = default) => Task.CompletedTask;
    }
}
