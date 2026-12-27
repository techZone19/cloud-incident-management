
using IncidentQuery.Api.Caching.DependencyInjection;
using IncidentQuery.Api.Data;
using IncidentQuery.Api.Data.DependencyInjection;
using IncidentQuery.Api.Services;
using IncidentQuery.Api.Services.DependencyInjection;
using IncidentQuery.Api.Resilience.DependencyInjection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Caching.StackExchangeRedis;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Polly;

namespace IncidentQuery.UnitTests.DependencyInjection;

public sealed class IncidentQueryServiceRegistrationTests
{
    [Fact]
    public void AddIncidentQueryServices_ShouldRegisterExpectedServices()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:IncidentReadDatabase"] =
                    "Server=localhost;Database=IncidentQueryTests;" +
                    "User Id=test;Password=NotARealPassword;" +
                    "TrustServerCertificate=True",

                ["Redis:Configuration"] = "localhost:6379"
            })
            .Build();

        var services = new ServiceCollection();
        services.AddLogging();

        services
            .AddIncidentQueryDatabase(configuration)
            .AddIncidentQueryRedis(configuration)
            .AddIncidentQueryResilience()
            .AddIncidentQueryApplication();

        using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();

        var queryService =
            scope.ServiceProvider.GetRequiredService<IIncidentQueryService>();

        Assert.IsType<IncidentQueryService>(queryService);

        var dbContext =
            scope.ServiceProvider.GetRequiredService<IncidentReadDbContext>();

        Assert.Equal(
            "Microsoft.EntityFrameworkCore.SqlServer",
            dbContext.Database.ProviderName);

        Assert.NotNull(
            scope.ServiceProvider.GetRequiredService<IDistributedCache>());

        Assert.NotNull(
            provider.GetRequiredService<ResiliencePipeline>());

        var redisOptions =
            provider.GetRequiredService<IOptions<RedisCacheOptions>>().Value;

        Assert.Equal("CloudIncidentManagement:", redisOptions.InstanceName);

        Assert.NotNull(redisOptions.ConfigurationOptions);

        Assert.Equal(1000, redisOptions.ConfigurationOptions!.ConnectTimeout);
        Assert.Equal(1000, redisOptions.ConfigurationOptions.AsyncTimeout);
        Assert.Equal(1000, redisOptions.ConfigurationOptions.SyncTimeout);
        Assert.Equal(0, redisOptions.ConfigurationOptions.ConnectRetry);
        Assert.False(redisOptions.ConfigurationOptions.AbortOnConnectFail);
    }

    [Fact]
    public void AddIncidentQueryDatabase_ShouldThrow_WhenConnectionStringIsMissing()
    {
        var configuration = new ConfigurationBuilder().Build();

        var exception = Assert.Throws<InvalidOperationException>(
            () => new ServiceCollection()
                .AddIncidentQueryDatabase(configuration));

        Assert.Contains("IncidentReadDatabase", exception.Message);
    }

    [Fact]
    public void AddIncidentQueryRedis_ShouldThrow_WhenConfigurationIsMissing()
    {
        var configuration = new ConfigurationBuilder().Build();

        var exception = Assert.Throws<InvalidOperationException>(
            () => new ServiceCollection()
                .AddIncidentQueryRedis(configuration));

        Assert.Contains("Redis configuration is required", exception.Message);
    }
}
