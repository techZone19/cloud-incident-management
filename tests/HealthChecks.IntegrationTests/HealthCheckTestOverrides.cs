
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace HealthChecks.IntegrationTests;

internal static class HealthCheckTestOverrides
{
    private static readonly string[] ReadyTags = ["ready"];
    public static void Replace(
        IServiceCollection services,
        params (string Name, HealthStatus Status)[] checks)
    {
        services.PostConfigure<HealthCheckServiceOptions>(options =>
        {
            options.Registrations.Clear();

            foreach (var (name, status) in checks)
            {
                options.Registrations.Add(
                    new HealthCheckRegistration(
                        name,
                        _ => new FixedHealthCheck(status),
                        HealthStatus.Unhealthy,
                        ReadyTags));
            }
        });
    }

    private sealed class FixedHealthCheck : IHealthCheck
    {
        private readonly HealthStatus _status;

        public FixedHealthCheck(HealthStatus status)
        {
            _status = status;
        }

        public Task<HealthCheckResult> CheckHealthAsync(
            HealthCheckContext context,
            CancellationToken cancellationToken = default)
        {
            var result = _status switch
            {
                HealthStatus.Healthy => HealthCheckResult.Healthy(),
                HealthStatus.Degraded => HealthCheckResult.Degraded(),
                _ => HealthCheckResult.Unhealthy()
            };

            return Task.FromResult(result);
        }
    }
}
