
extern alias Query;

using System.Net;
using System.Net.Http.Headers;
using EventIngestion.Api.Contracts;

namespace CloudIncidentManagement.ApiSecurity.IntegrationTests;

public sealed class EventIngestionApiSecurityTests
    : IClassFixture<EventIngestionSecurityWebApplicationFactory>
{
    private readonly EventIngestionSecurityWebApplicationFactory _factory;

    public EventIngestionApiSecurityTests(
        EventIngestionSecurityWebApplicationFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task PostEvents_WithoutToken_ReturnsUnauthorized()
    {
        using var client = _factory.CreateClient();
        using var request = CreatePostRequest();

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task PostEvents_WithInvalidToken_ReturnsUnauthorized()
    {
        using var client = _factory.CreateClient();

        using var request = CreatePostRequest("invalid.jwt.token");

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task PostEvents_WithReadRole_ReturnsForbidden()
    {
        using var client = _factory.CreateClient();

        using var request = CreatePostRequest(
            TestJwtBearerConfiguration.CreateToken(
                TestJwtBearerConfiguration.ReadRole));

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task PostEvents_WithWriteRole_ReturnsAccepted()
    {
        using var client = _factory.CreateClient();

        using var request = CreatePostRequest(
            TestJwtBearerConfiguration.CreateToken(
                TestJwtBearerConfiguration.WriteRole));

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
    }

    private static HttpRequestMessage CreatePostRequest(
        string? token = null)
    {
        var request = new HttpRequestMessage(
            HttpMethod.Post,
            "/api/events")
        {
            Content = JsonContent.Create(
                new EventRequest(
                    "security-integration-test",
                    "Low",
                    "Testing API authorization"))
        };

        if (token is not null)
        {
            request.Headers.Authorization =
                new AuthenticationHeaderValue("Bearer", token);
        }

        return request;
    }
}
