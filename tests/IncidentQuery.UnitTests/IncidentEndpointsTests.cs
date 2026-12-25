
using IncidentQuery.Api.Contracts;
using IncidentQuery.Api.Endpoints;
using IncidentQuery.Api.Services;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace IncidentQuery.UnitTests;

public sealed class IncidentEndpointsTests
{
    [Fact]
    public async Task GetIncidentsAsync_UsesDefaultPagination_WhenParametersAreOmitted()
    {
        var queryService = new StubIncidentQueryService();
        await using var app = CreateApp(queryService);

        var response = await InvokeEndpointAsync(app);

        Assert.Equal(StatusCodes.Status200OK, response.StatusCode);
        Assert.Equal(1, queryService.LastPage);
        Assert.Equal(20, queryService.LastPageSize);
        Assert.Null(queryService.LastSeverity);
        Assert.Equal(1, queryService.GetIncidentsCallCount);
    }

    [Fact]
    public async Task GetIncidentsAsync_PassesRequestedParametersToQueryService()
    {
        var queryService = new StubIncidentQueryService();
        var eventId = Guid.NewGuid();

        queryService.IncidentsResult = new PagedResponse<IncidentResponse>(
            new[]
            {
                CreateIncidentResponse(eventId)
            },
            2,
            10,
            1,
            1);

        await using var app = CreateApp(queryService);

        var response = await InvokeEndpointAsync(
            app,
            queryString: "?page=2&pageSize=10&severity=High");

        Assert.Equal(StatusCodes.Status200OK, response.StatusCode);
        Assert.Equal(2, queryService.LastPage);
        Assert.Equal(10, queryService.LastPageSize);
        Assert.Equal("High", queryService.LastSeverity);
        Assert.Contains(eventId.ToString(), response.Body);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public async Task GetIncidentsAsync_ReturnsBadRequest_WhenPageIsLessThanOne(
        int page)
    {
        var queryService = new StubIncidentQueryService();
        await using var app = CreateApp(queryService);

        var response = await InvokeEndpointAsync(
            app,
            queryString: $"?page={page}");

        Assert.Equal(StatusCodes.Status400BadRequest, response.StatusCode);
        Assert.Contains(
            "Page must be greater than or equal to 1.",
            response.Body);
        Assert.Equal(0, queryService.GetIncidentsCallCount);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(101)]
    public async Task GetIncidentsAsync_ReturnsBadRequest_WhenPageSizeIsOutsideAllowedRange(
        int pageSize)
    {
        var queryService = new StubIncidentQueryService();
        await using var app = CreateApp(queryService);

        var response = await InvokeEndpointAsync(
            app,
            queryString: $"?pageSize={pageSize}");

        Assert.Equal(StatusCodes.Status400BadRequest, response.StatusCode);
        Assert.Contains(
            "PageSize must be between 1 and 100.",
            response.Body);
        Assert.Equal(0, queryService.GetIncidentsCallCount);
    }

    [Fact]
    public async Task GetIncidentsAsync_ReturnsBadRequest_WhenRequestedPageIsTooLarge()
    {
        var queryService = new StubIncidentQueryService();
        await using var app = CreateApp(queryService);

        var response = await InvokeEndpointAsync(
            app,
            queryString: $"?page={int.MaxValue}&pageSize=100");

        Assert.Equal(StatusCodes.Status400BadRequest, response.StatusCode);
        Assert.Contains("The requested page is too large.", response.Body);
        Assert.Equal(0, queryService.GetIncidentsCallCount);
    }

    [Fact]
    public async Task GetIncidentByEventIdAsync_ReturnsIncident_WhenIncidentExists()
    {
        var eventId = Guid.NewGuid();
        var incident = CreateIncidentResponse(eventId);

        var queryService = new StubIncidentQueryService
        {
            IncidentResult = incident
        };

        await using var app = CreateApp(queryService);

        var response = await InvokeEndpointAsync(
            app,
            byEventId: true,
            eventId: eventId);

        Assert.Equal(StatusCodes.Status200OK, response.StatusCode);
        Assert.Equal(eventId, queryService.LastRequestedEventId);
        Assert.Contains(eventId.ToString(), response.Body);
        Assert.Contains("payment-service", response.Body);
    }

    [Fact]
    public async Task GetIncidentByEventIdAsync_ReturnsNotFound_WhenIncidentDoesNotExist()
    {
        var eventId = Guid.NewGuid();

        var queryService = new StubIncidentQueryService
        {
            IncidentResult = null
        };

        await using var app = CreateApp(queryService);

        var response = await InvokeEndpointAsync(
            app,
            byEventId: true,
            eventId: eventId);

        Assert.Equal(StatusCodes.Status404NotFound, response.StatusCode);
        Assert.Equal(eventId, queryService.LastRequestedEventId);
        Assert.Equal(1, queryService.GetIncidentByEventIdCallCount);
    }

    private static WebApplication CreateApp(
        StubIncidentQueryService queryService)
    {
        var builder = WebApplication.CreateBuilder();

        builder.Services.AddSingleton<IIncidentQueryService>(
            queryService);

        var app = builder.Build();

        app.MapIncidentEndpoints();

        return app;
    }

    private static async Task<EndpointResponse> InvokeEndpointAsync(
        WebApplication app,
        string? queryString = null,
        bool byEventId = false,
        Guid? eventId = null)
    {
        var endpoints = ((IEndpointRouteBuilder)app)
            .DataSources
            .SelectMany(source => source.Endpoints)
            .OfType<RouteEndpoint>();

        var endpoint = endpoints.Single(candidate =>
            candidate.RoutePattern.Parameters.Any(
                parameter => parameter.Name == "eventId") == byEventId);

        var context = new DefaultHttpContext();

        context.RequestServices = app.Services;
        context.Request.Method = HttpMethods.Get;

        context.Request.QueryString = queryString is null
            ? QueryString.Empty
            : new QueryString(queryString);

        if (eventId.HasValue)
        {
            context.Request.RouteValues = new RouteValueDictionary
            {
                ["eventId"] = eventId.Value.ToString()
            };
        }

        context.SetEndpoint(endpoint);

        var responseBody = new MemoryStream();
        context.Response.Body = responseBody;

        await endpoint.RequestDelegate!(context);

        responseBody.Position = 0;

        using var reader = new StreamReader(responseBody);
        var body = await reader.ReadToEndAsync();

        return new EndpointResponse(
            context.Response.StatusCode,
            body);
    }

    private static IncidentResponse CreateIncidentResponse(Guid eventId)
    {
        return new IncidentResponse(
            Guid.NewGuid(),
            eventId,
            "payment-service",
            "High",
            "Payment processing failure",
            DateTimeOffset.UtcNow);
    }

    private sealed class StubIncidentQueryService : IIncidentQueryService
    {
        public int GetIncidentsCallCount { get; private set; }

        public int GetIncidentByEventIdCallCount { get; private set; }

        public int? LastPage { get; private set; }

        public int? LastPageSize { get; private set; }

        public string? LastSeverity { get; private set; }

        public Guid? LastRequestedEventId { get; private set; }

        public PagedResponse<IncidentResponse> IncidentsResult { get; set; } =
            new(
                Array.Empty<IncidentResponse>(),
                1,
                20,
                0,
                0);

        public IncidentResponse? IncidentResult { get; set; }

        public Task<PagedResponse<IncidentResponse>> GetIncidentsAsync(
            int page,
            int pageSize,
            string? severity,
            CancellationToken cancellationToken)
        {
            GetIncidentsCallCount++;

            LastPage = page;
            LastPageSize = pageSize;
            LastSeverity = severity;

            return Task.FromResult(IncidentsResult);
        }

        public Task<IncidentResponse?> GetIncidentByEventIdAsync(
            Guid eventId,
            CancellationToken cancellationToken)
        {
            GetIncidentByEventIdCallCount++;

            LastRequestedEventId = eventId;

            return Task.FromResult(IncidentResult);
        }
    }

    private sealed record EndpointResponse(
        int StatusCode,
        string Body);
}
