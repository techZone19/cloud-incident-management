using Microsoft.Extensions.Caching.StackExchangeRedis;
using StackExchange.Redis;

namespace IncidentQuery.Api.Caching.DependencyInjection;

public static class RedisServiceCollectionExtensions
{
    public static IServiceCollection AddIncidentQueryRedis(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        var redisConfiguration =
            configuration["Redis:Configuration"];

        if (string.IsNullOrWhiteSpace(redisConfiguration))
        {
            throw new InvalidOperationException(
                "Redis configuration is required.");
        }

        var redisOptions =
            ConfigurationOptions.Parse(redisConfiguration);

        redisOptions.ConnectTimeout = 1000;
        redisOptions.AsyncTimeout = 1000;
        redisOptions.SyncTimeout = 1000;
        redisOptions.ConnectRetry = 0;
        redisOptions.AbortOnConnectFail = false;

        services.AddStackExchangeRedisCache(options =>
        {
            options.ConfigurationOptions = redisOptions;
            options.InstanceName = "CloudIncidentManagement:";
        });

        return services;
    }
}
