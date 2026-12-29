using CloudIncidentManagement.Security.Authorization;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace CloudIncidentManagement.Security.Authentication;

public static class IncidentApiSecurityExtensions
{
    public static IServiceCollection AddIncidentApiSecurity(
        this IServiceCollection services,
        IConfiguration configuration,
        IHostEnvironment environment)
    {
        var mode = configuration["Authentication:Mode"];

        if (string.IsNullOrWhiteSpace(mode))
        {
            throw new InvalidOperationException(
                "Authentication:Mode must be configured.");
        }

        var authentication = services.AddAuthentication(
            JwtBearerDefaults.AuthenticationScheme);

        switch (mode.Trim())
        {
            case "LocalJwt":
                if (!environment.IsDevelopment())
                {
                    throw new InvalidOperationException(
                        "LocalJwt authentication is permitted only in Development.");
                }

                // Uses dotnet user-jwts configuration and User Secrets.
                authentication.AddJwtBearer();
                break;

            case "Entra":
                var tenantId = configuration["Authentication:Entra:TenantId"];
                var audience = configuration["Authentication:Entra:Audience"];

                if (!Guid.TryParse(tenantId, out var tenantGuid) ||
                    tenantGuid == Guid.Empty)
                {
                    throw new InvalidOperationException(
                        "A valid Entra tenant ID must be configured.");
                }

                if (string.IsNullOrWhiteSpace(audience))
                {
                    throw new InvalidOperationException(
                        "Authentication:Entra:Audience must be configured.");
                }

                authentication.AddJwtBearer(options =>
                {
                    options.Authority =
                        $"https://login.microsoftonline.com/{tenantGuid:D}/v2.0";

                    options.Audience = audience;
                    options.MapInboundClaims = false;
                    options.TokenValidationParameters.RoleClaimType = "roles";
                    options.TokenValidationParameters.NameClaimType = "name";
                });

                break;

            default:
                throw new InvalidOperationException(
                    $"Unsupported authentication mode: {mode}");
        }

        services.AddAuthorization(options =>
        {
            options.AddPolicy(IncidentPolicies.Read, policy =>
                policy.RequireAuthenticatedUser()
                      .RequireRole(IncidentPolicies.Read));

            options.AddPolicy(IncidentPolicies.Write, policy =>
                policy.RequireAuthenticatedUser()
                      .RequireRole(IncidentPolicies.Write));
        });

        return services;
    }
}
