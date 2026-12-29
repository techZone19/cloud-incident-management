using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Tokens;

namespace CloudIncidentManagement.ApiSecurity.IntegrationTests;

internal static class TestJwtBearerConfiguration
{
    internal const string ReadRole = "Incidents.Read";
    internal const string WriteRole = "Incidents.Write";

    private const string Issuer =
        "https://cloud-incident-management.test";

    private const string Audience =
        "cloud-incident-management.integration-tests";

    // Synthetic test key only. Never used by the application.
    private static readonly byte[] SigningKeyBytes =
        Encoding.UTF8.GetBytes(
            "CloudIncidentManagement-IntegrationTest-Key-Not-For-Production");

    private static readonly SymmetricSecurityKey SigningKey =
        new(SigningKeyBytes);

    public static void Apply(IServiceCollection services)
    {
        services.PostConfigure<JwtBearerOptions>(
            JwtBearerDefaults.AuthenticationScheme,
            options =>
            {
                options.MapInboundClaims = true;

                options.TokenValidationParameters =
                    new TokenValidationParameters
                    {
                        ValidateIssuer = true,
                        ValidIssuer = Issuer,

                        ValidateAudience = true,
                        ValidAudience = Audience,

                        ValidateIssuerSigningKey = true,
                        IssuerSigningKey = SigningKey,

                        ValidateLifetime = true,
                        ClockSkew = TimeSpan.FromSeconds(5),

                        RoleClaimType = ClaimTypes.Role,
                        NameClaimType = ClaimTypes.Name
                    };
            });
    }

    public static string CreateToken(string role)
    {
        var now = DateTimeOffset.UtcNow;

        var header = Base64UrlEncode(
            JsonSerializer.SerializeToUtf8Bytes(
                new
                {
                    alg = "HS256",
                    typ = "JWT"
                }));

        var payload = Base64UrlEncode(
            JsonSerializer.SerializeToUtf8Bytes(
                new Dictionary<string, object>
                {
                    ["iss"] = Issuer,
                    ["aud"] = Audience,
                    ["nbf"] = now.AddSeconds(-30).ToUnixTimeSeconds(),
                    ["exp"] = now.AddMinutes(5).ToUnixTimeSeconds(),
                    ["role"] = role
                }));

        var signingInput = $"{header}.{payload}";

        var signature = HMACSHA256.HashData(
            SigningKeyBytes,
            Encoding.ASCII.GetBytes(signingInput));

        return $"{signingInput}.{Base64UrlEncode(signature)}";
    }

    private static string Base64UrlEncode(byte[] value)
    {
        return Convert.ToBase64String(value)
            .TrimEnd('=')
            .Replace('+', '-')
            .Replace('/', '_');
    }
}
