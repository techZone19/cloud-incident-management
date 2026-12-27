using IncidentQuery.Api.Services;

namespace IncidentQuery.Api.Services.DependencyInjection;

public static class ApplicationServiceCollectionExtensions
{
    public static IServiceCollection AddIncidentQueryApplication(
        this IServiceCollection services)
    {
        services.AddScoped<
            IIncidentQueryService,
            IncidentQueryService>();

        return services;
    }
}
