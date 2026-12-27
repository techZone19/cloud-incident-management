
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Caching.StackExchangeRedis;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace IncidentQuery.IntegrationTests.Infrastructure;

public sealed class RedisCacheFixture : IAsyncLifetime
{
    private readonly ServiceProvider _serviceProvider;

    public IDistributedCache Cache { get; }

    public RedisCacheFixture()
    {
        var configuration = new ConfigurationBuilder()
            .AddUserSecrets<RedisCacheFixture>(optional: false)
            .Build();

        var redisConfiguration = configuration["Redis:Configuration"]
            ?? throw new InvalidOperationException(
                "Redis integration-test configuration is missing.");

        var services = new ServiceCollection();

        services.AddLogging();

        services.AddStackExchangeRedisCache(options =>
        {
            options.Configuration = redisConfiguration;
            options.InstanceName =
                "CloudIncidentManagement:IntegrationTests:";
        });

        _serviceProvider = services.BuildServiceProvider();

        Cache = _serviceProvider.GetRequiredService<IDistributedCache>();
    }

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        await _serviceProvider.DisposeAsync();
    }
}
