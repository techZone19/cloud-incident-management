extern alias Query;

using System.Net;
using System.Net.Http.Headers;

namespace CloudIncidentManagement.ApiSecurity.IntegrationTests;

public sealed class IncidentQueryApiSecurityTests
    : IClassFixture<IncidentQuerySecurityWebApplicationFactory>
{
    private readonly IncidentQuerySecurityWebApplicationFactory _factory;

    public IncidentQueryApiSecurityTests(
        IncidentQuerySecurityWebApplicationFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task GetIncidents_WithoutToken_ReturnsUnauthorized()
    {
        using var client = _factory.CreateClient();

        using var request = CreateGetRequest("/api/incidents");

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task GetIncidents_WithInvalidToken_ReturnsUnauthorized()
    {
        using var client = _factory.CreateClient();

        using var request = CreateGetRequest(
            "/api/incidents",
            "invalid.jwt.token");

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task GetIncidents_WithWriteRole_ReturnsForbidden()
    {
        using var client = _factory.CreateClient();

        using var request = CreateGetRequest(
            "/api/incidents",
            TestJwtBearerConfiguration.CreateToken(
                TestJwtBearerConfiguration.WriteRole));

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task GetIncidents_WithReadRole_ReturnsOk()
    {
        using var client = _factory.CreateClient();

        using var request = CreateGetRequest(
            "/api/incidents",
            TestJwtBearerConfiguration.CreateToken(
                TestJwtBearerConfiguration.ReadRole));

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task GetIncidentByEventId_WithoutToken_ReturnsUnauthorized()
    {
        using var client = _factory.CreateClient();

        var eventId = Guid.NewGuid();

        using var request = CreateGetRequest(
            $"/api/incidents/{eventId}");

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task GetIncidentByEventId_WithWriteRole_ReturnsForbidden()
    {
        using var client = _factory.CreateClient();

        var eventId = Guid.NewGuid();

        using var request = CreateGetRequest(
            $"/api/incidents/{eventId}",
            TestJwtBearerConfiguration.CreateToken(
                TestJwtBearerConfiguration.WriteRole));

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task GetIncidentByEventId_WithReadRole_ReturnsNotFound()
    {
        using var client = _factory.CreateClient();

        var eventId = Guid.NewGuid();

        using var request = CreateGetRequest(
            $"/api/incidents/{eventId}",
            TestJwtBearerConfiguration.CreateToken(
                TestJwtBearerConfiguration.ReadRole));

        using var response = await client.SendAsync(request);

        // The test query service returns null.
        // 404 confirms authentication and authorization succeeded.
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    private static HttpRequestMessage CreateGetRequest(
        string path,
        string? token = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, path);

        if (token is not null)
        {
            request.Headers.Authorization =
                new AuthenticationHeaderValue("Bearer", token);
        }

        return request;
    }
}
