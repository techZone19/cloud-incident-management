using Polly;
using Polly.CircuitBreaker;
using StackExchange.Redis;

namespace IncidentQuery.Api.Resilience.DependencyInjection;

public static class ResilienceServiceCollectionExtensions
{
    public static IServiceCollection AddIncidentQueryResilience(
        this IServiceCollection services)
    {
        services.AddSingleton<ResiliencePipeline>(serviceProvider =>
        {
            var logger = serviceProvider
                .GetRequiredService<ILoggerFactory>()
                .CreateLogger("RedisCircuitBreaker");

            return new ResiliencePipelineBuilder()
                .AddCircuitBreaker(new CircuitBreakerStrategyOptions
                {
                    FailureRatio = 0.5,
                    MinimumThroughput = 5,
                    SamplingDuration = TimeSpan.FromSeconds(10),
                    BreakDuration = TimeSpan.FromSeconds(30),

                    ShouldHandle = new PredicateBuilder()
                        .Handle<RedisException>(),

                    OnOpened = args =>
                    {
                        logger.LogWarning(
                            "Redis circuit breaker OPENED. Break duration: {BreakDuration}",
                            args.BreakDuration);

                        return ValueTask.CompletedTask;
                    },

                    OnHalfOpened = _ =>
                    {
                        logger.LogInformation(
                            "Redis circuit breaker HALF-OPENED. Testing Redis recovery.");

                        return ValueTask.CompletedTask;
                    },

                    OnClosed = _ =>
                    {
                        logger.LogInformation(
                            "Redis circuit breaker CLOSED. Redis is available again.");

                        return ValueTask.CompletedTask;
                    }
                })
                .Build();
        });

        return services;
    }
}
