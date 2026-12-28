
using System.Net;
using System.Text.Json;
using CloudIncidentManagement.Contracts.Events;
using EventIngestion.Api.Messaging;
using Moq;
using System.Diagnostics;

namespace EventIngestion.UnitTests;

public class EventIngestionApiTests
{
    [Fact]
    public async Task PostEvent_WithValidRequest_ReturnsAccepted()
    {
        // Arrange
        await using var factory = new CustomWebApplicationFactory();
        using var client = factory.CreateClient();

        var request = new
        {
            Source = "AzureAppService",
            Severity = "Critical",
            Message = "Database connection timeout"
        };
        var publishedEvents = new List<IncidentCreatedEvent>();
        factory.EventPublisherMock
            .Setup(publisher => publisher.PublishAsync(
                It.IsAny<IncidentCreatedEvent>(),
                It.IsAny<CancellationToken>()))
            .Callback<IncidentCreatedEvent, CancellationToken>(
                (incidentEvent, _) => publishedEvents.Add(incidentEvent))
            .Returns(Task.CompletedTask);

        // Act
        var response = await client.PostAsJsonAsync("/api/events", request);

        // Assert
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        using var responseJson = await JsonDocument.ParseAsync(
            await response.Content.ReadAsStreamAsync());
        var responseBody = responseJson.RootElement;
        var publishedEvent = Assert.Single(publishedEvents);

        Assert.Equal(publishedEvent.EventId, responseBody.GetProperty("eventId").GetGuid());
        Assert.Equal("Received", responseBody.GetProperty("status").GetString());
        Assert.Equal(request.Source, responseBody.GetProperty("source").GetString());
        Assert.Equal(request.Severity, responseBody.GetProperty("severity").GetString());
        Assert.Equal(request.Message, responseBody.GetProperty("message").GetString());
        factory.EventPublisherMock.Verify(
            publisher => publisher.PublishAsync(
                It.IsAny<IncidentCreatedEvent>(),
                It.IsAny<CancellationToken>()),
            Times.Once);
    }


    [Fact]
    public async Task PostEvent_WithEmptySource_ReturnsBadRequest()
    {
        // Arrange
        await using var factory = new CustomWebApplicationFactory();
        using var client = factory.CreateClient();

        var request = new
        {
            Source = "",
            Severity = "Critical",
            Message = "Database connection timeout"
        };

        // Act
        var response = await client.PostAsJsonAsync("/api/events", request);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        factory.EventPublisherMock.Verify(
            publisher => publisher.PublishAsync(
                It.IsAny<IncidentCreatedEvent>(),
                It.IsAny<CancellationToken>()),
            Times.Never);
    }


    [Fact]
    public async Task PostEvent_WithEmptyMessage_ReturnsBadRequest()
    {
        // Arrange
        await using var factory = new CustomWebApplicationFactory();
        using var client = factory.CreateClient();

        var request = new
        {
            Source = "AzureAppService",
            Severity = "Critical",
            Message = ""
        };

        // Act
        var response = await client.PostAsJsonAsync("/api/events", request);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        factory.EventPublisherMock.Verify(
            publisher => publisher.PublishAsync(
                It.IsAny<IncidentCreatedEvent>(),
                It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task PostEvent_WithEmptySeverity_ReturnsBadRequest()
    {
        // Arrange
        await using var factory = new CustomWebApplicationFactory();
        using var client = factory.CreateClient();

        var request = new
        {
            Source = "AzureAppService",
            Severity = "",
            Message = "Database connection timeout"
        };

        // Act
        var response = await client.PostAsJsonAsync("/api/events", request);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        factory.EventPublisherMock.Verify(
            publisher => publisher.PublishAsync(
                It.IsAny<IncidentCreatedEvent>(),
                It.IsAny<CancellationToken>()),
            Times.Never);
    }
    [Fact]
    public async Task PostEvent_WithTraceParent_PreservesTraceContextWhenPublishing()
    {
        const string traceId = "4bf92f3577b34da6a3ce929d0e0e4736";
        const string parentSpanId = "00f067aa0ba902b7";

        string? publishedTraceId = null;

        await using var factory = new CustomWebApplicationFactory();
        using var client = factory.CreateClient();

        factory.EventPublisherMock
            .Setup(publisher => publisher.PublishAsync(
                It.IsAny<IncidentCreatedEvent>(),
                It.IsAny<CancellationToken>()))
            .Callback<IncidentCreatedEvent, CancellationToken>(
                (_, _) => publishedTraceId =
                    Activity.Current?.TraceId.ToHexString())
            .Returns(Task.CompletedTask);

        client.DefaultRequestHeaders.TryAddWithoutValidation(
            "traceparent",
            $"00-{traceId}-{parentSpanId}-01");

        var request = new
        {
            Source = "AzureAppService",
            Severity = "Critical",
            Message = "Trace context propagation test"
        };

        var response = await client.PostAsJsonAsync("/api/events", request);

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        Assert.Equal(traceId, publishedTraceId);
    }

}
