
using System.Security.Claims;
using CloudIncidentManagement.Security.Authentication;
using CloudIncidentManagement.Security.Authorization;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace CloudIncidentManagement.Security.UnitTests;

public sealed class IncidentApiSecurityExtensionsTests
{
    private const string ValidTenantId =
        "11111111-2222-3333-4444-555555555555";

    private const string ValidAudience =
        "api://cloud-incident-management";

    // 1. Authentication mode validation

    [Fact]
    public void AddIncidentApiSecurity_Throws_WhenAuthenticationModeIsMissing()
    {
        var exception = Assert.Throws<InvalidOperationException>(
            () => CreateServices(mode: null));

        Assert.Equal(
            "Authentication:Mode must be configured.",
            exception.Message);
    }

    [Fact]
    public void AddIncidentApiSecurity_Throws_WhenAuthenticationModeIsUnsupported()
    {
        var exception = Assert.Throws<InvalidOperationException>(
            () => CreateServices(mode: "Unsupported"));

        Assert.Contains("Unsupported authentication mode", exception.Message);
    }

    // 2. LocalJwt environment restrictions

    [Fact]
    public async Task AddIncidentApiSecurity_RegistersBearerScheme_ForLocalJwtInDevelopment()
    {
        using var provider = CreateServices(
            mode: "LocalJwt",
            environmentName: Environments.Development)
            .BuildServiceProvider();

        var schemeProvider =
            provider.GetRequiredService<IAuthenticationSchemeProvider>();

        var scheme = await schemeProvider.GetSchemeAsync(
            JwtBearerDefaults.AuthenticationScheme);

        Assert.NotNull(scheme);
        Assert.Equal(JwtBearerDefaults.AuthenticationScheme, scheme.Name);
    }

    [Theory]
    [InlineData("Production")]
    [InlineData("Staging")]
    public void AddIncidentApiSecurity_Throws_WhenLocalJwtIsUsedOutsideDevelopment(
        string environmentName)
    {
        var exception = Assert.Throws<InvalidOperationException>(
            () => CreateServices(
                mode: "LocalJwt",
                environmentName: environmentName));

        Assert.Contains(
            "permitted only in Development",
            exception.Message);
    }

    // 3. Entra configuration validation

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not-a-guid")]
    [InlineData("00000000-0000-0000-0000-000000000000")]
    public void AddIncidentApiSecurity_Throws_WhenEntraTenantIdIsInvalid(
        string? tenantId)
    {
        var exception = Assert.Throws<InvalidOperationException>(
            () => CreateServices(
                mode: "Entra",
                tenantId: tenantId));

        Assert.Contains("valid Entra tenant ID", exception.Message);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void AddIncidentApiSecurity_Throws_WhenEntraAudienceIsMissing(
        string? audience)
    {
        var exception = Assert.Throws<InvalidOperationException>(
            () => CreateServices(
                mode: "Entra",
                audience: audience));

        Assert.Contains("Audience must be configured", exception.Message);
    }

    // 4. Entra JWT validation configuration

    [Fact]
    public void AddIncidentApiSecurity_ConfiguresEntraJwtBearerOptionsCorrectly()
    {
        using var provider = CreateServices(
            mode: "Entra").BuildServiceProvider();

        var options = provider
            .GetRequiredService<IOptionsMonitor<JwtBearerOptions>>()
            .Get(JwtBearerDefaults.AuthenticationScheme);

        Assert.Equal(
            $"https://login.microsoftonline.com/{ValidTenantId}/v2.0",
            options.Authority);

        Assert.Equal(ValidAudience, options.Audience);

        Assert.False(options.MapInboundClaims);

        Assert.Equal(
            "roles",
            options.TokenValidationParameters.RoleClaimType);

        Assert.Equal(
            "name",
            options.TokenValidationParameters.NameClaimType);
    }

    // 5. Authorization policy: correct role grants access

    [Theory]
    [InlineData(IncidentPolicies.Read, IncidentPolicies.Read)]
    [InlineData(IncidentPolicies.Write, IncidentPolicies.Write)]
    public async Task AuthorizationPolicy_AllowsAuthenticatedUserWithRequiredRole(
        string policyName,
        string role)
    {
        var user = CreateAuthenticatedUser(role);

        var authorized = await IsAuthorizedAsync(policyName, user);

        Assert.True(authorized);
    }

    // 6. Authorization policy: unauthenticated users are denied

    [Theory]
    [InlineData(IncidentPolicies.Read, IncidentPolicies.Read)]
    [InlineData(IncidentPolicies.Write, IncidentPolicies.Write)]
    public async Task AuthorizationPolicy_DeniesUnauthenticatedUserEvenWithCorrectRole(
        string policyName,
        string role)
    {
        var user = new ClaimsPrincipal(
            new ClaimsIdentity(
                new[] { new Claim(ClaimTypes.Role, role) }));

        var authorized = await IsAuthorizedAsync(policyName, user);

        Assert.False(authorized);
    }

    // 7. Authorization policy: incorrect role is denied

    [Theory]
    [InlineData(IncidentPolicies.Read, IncidentPolicies.Write)]
    [InlineData(IncidentPolicies.Write, IncidentPolicies.Read)]
    public async Task AuthorizationPolicy_DeniesAuthenticatedUserWithWrongRole(
        string policyName,
        string wrongRole)
    {
        var user = CreateAuthenticatedUser(wrongRole);

        var authorized = await IsAuthorizedAsync(policyName, user);

        Assert.False(authorized);
    }

    // Test helpers

    private static ClaimsPrincipal CreateAuthenticatedUser(string role)
    {
        var identity = new ClaimsIdentity(
            new[]
            {
                new Claim(ClaimTypes.Role, role)
            },
            authenticationType: "Test");

        return new ClaimsPrincipal(identity);
    }

    private static async Task<bool> IsAuthorizedAsync(
        string policyName,
        ClaimsPrincipal user)
    {
        using var provider = CreateServices().BuildServiceProvider();

        var authorizationService =
            provider.GetRequiredService<IAuthorizationService>();

        var result = await authorizationService.AuthorizeAsync(
            user,
            resource: null,
            policyName: policyName);

        return result.Succeeded;
    }

    private static ServiceCollection CreateServices(
        string? mode = "LocalJwt",
        string environmentName = "Development",
        string? tenantId = ValidTenantId,
        string? audience = ValidAudience)
    {
        var settings = new Dictionary<string, string?>();

        if (mode is not null)
        {
            settings["Authentication:Mode"] = mode;
        }

        if (tenantId is not null)
        {
            settings["Authentication:Entra:TenantId"] = tenantId;
        }

        if (audience is not null)
        {
            settings["Authentication:Entra:Audience"] = audience;
        }

        IConfiguration configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(settings)
            .Build();

        var services = new ServiceCollection();

        services.AddLogging();

        services.AddIncidentApiSecurity(
            configuration,
            new TestHostEnvironment(environmentName));

        return services;
    }

    private sealed class TestHostEnvironment : IHostEnvironment
    {
        public TestHostEnvironment(string environmentName)
        {
            EnvironmentName = environmentName;
        }

        public string EnvironmentName { get; set; }

        public string ApplicationName { get; set; } =
            "CloudIncidentManagement.Security.UnitTests";

        public string ContentRootPath { get; set; } =
            AppContext.BaseDirectory;

        public IFileProvider ContentRootFileProvider { get; set; } =
            new NullFileProvider();
    }
}
