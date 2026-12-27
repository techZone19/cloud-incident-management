using Microsoft.EntityFrameworkCore;

namespace IncidentQuery.Api.Data.DependencyInjection;

public static class DatabaseServiceCollectionExtensions
{
    public static IServiceCollection AddIncidentQueryDatabase(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        var connectionString =
            configuration.GetConnectionString("IncidentReadDatabase");

        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw new InvalidOperationException(
                "Connection string 'IncidentReadDatabase' is required.");
        }

        services.AddDbContext<IncidentReadDbContext>(
            options => options.UseSqlServer(connectionString));

        return services;
    }
}
