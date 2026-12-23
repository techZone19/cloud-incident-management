
using CloudIncidentManagement.Contracts.Events;
using EventIngestion.Api.Messaging;
using EventIngestion.Api.Services;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace EventIngestion.UnitTests;

public class EventIngestionServiceTests
{
    [Fact]
    public async Task ReceiveEventAsync_ShouldReturnValidEventId()
    {
        // Arrange
        var logger = NullLogger<EventIngestionService>.Instance;
        var publisherMock = new Mock<IEventPublisher>();
        var publishedEvents = new List<IncidentCreatedEvent>();
        publisherMock
            .Setup(publisher => publisher.PublishAsync(
                It.IsAny<IncidentCreatedEvent>(),
                It.IsAny<CancellationToken>()))
            .Callback<IncidentCreatedEvent, CancellationToken>(
                (incidentEvent, _) => publishedEvents.Add(incidentEvent))
            .Returns(Task.CompletedTask);

        var service = new EventIngestionService(logger, publisherMock.Object);
        var operationStartedAt = DateTimeOffset.UtcNow;

        // Act
        Guid eventId = await service.ReceiveEventAsync(
            "AzureAppService",
            "Critical",
            "Database connection timeout");
        var operationCompletedAt = DateTimeOffset.UtcNow;

        // Assert
        Assert.NotEqual(Guid.Empty, eventId);
        var publishedEvent = Assert.Single(publishedEvents);
        Assert.Equal("AzureAppService", publishedEvent.Source);
        Assert.Equal("Critical", publishedEvent.Severity);
        Assert.Equal("Database connection timeout", publishedEvent.Message);
        Assert.Equal(eventId, publishedEvent.EventId);
        Assert.Equal(TimeSpan.Zero, publishedEvent.OccurredAtUtc.Offset);
        Assert.InRange(
            publishedEvent.OccurredAtUtc,
            operationStartedAt,
            operationCompletedAt);

        publisherMock.Verify(
            publisher => publisher.PublishAsync(
                It.IsAny<IncidentCreatedEvent>(),
                It.IsAny<CancellationToken>()),
            Times.Once);
    }


    [Fact]
    public async Task ReceiveEventAsync_ShouldGenerateUniqueIds_ForDifferentEvents()
    {
        // Arrange
        var logger = NullLogger<EventIngestionService>.Instance;
        var publisherMock = new Mock<IEventPublisher>();
        publisherMock
            .Setup(publisher => publisher.PublishAsync(
                It.IsAny<IncidentCreatedEvent>(),
                It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        var service = new EventIngestionService(logger, publisherMock.Object);

        // Act
        Guid firstEventId = await service.ReceiveEventAsync(
            "AzureAppService",
            "Critical",
            "Database connection timeout");

        Guid secondEventId = await service.ReceiveEventAsync(
            "RabbitMQ",
            "Warning",
            "Message queue is unavailable");

        // Assert
        Assert.NotEqual(firstEventId, secondEventId);
    }

    [Fact]
    public async Task ReceiveEventAsync_PropagatesCancellationTokenToPublisher()
    {
        // Arrange
        var logger = NullLogger<EventIngestionService>.Instance;
        var publisherMock = new Mock<IEventPublisher>();
        CancellationToken receivedToken = default;
        publisherMock
            .Setup(publisher => publisher.PublishAsync(
                It.IsAny<IncidentCreatedEvent>(),
                It.IsAny<CancellationToken>()))
            .Callback<IncidentCreatedEvent, CancellationToken>(
                (_, cancellationToken) => receivedToken = cancellationToken)
            .Returns(Task.CompletedTask);

        var service = new EventIngestionService(logger, publisherMock.Object);
        using var cts = new CancellationTokenSource();

        // Act
        await service.ReceiveEventAsync(
            "AzureAppService",
            "Critical",
            "Database connection timeout",
            cts.Token);

        // Assert
        Assert.Equal(cts.Token, receivedToken);
        publisherMock.Verify(
            publisher => publisher.PublishAsync(
                It.IsAny<IncidentCreatedEvent>(),
                cts.Token),
            Times.Once);
    }

    [Fact]
    public async Task ReceiveEventAsync_WhenPublishingFails_PropagatesException()
    {
        // Arrange
        var logger = NullLogger<EventIngestionService>.Instance;
        var publisherMock = new Mock<IEventPublisher>();
        var expectedException = new InvalidOperationException("Publishing failed.");
        publisherMock
            .Setup(publisher => publisher.PublishAsync(
                It.IsAny<IncidentCreatedEvent>(),
                It.IsAny<CancellationToken>()))
            .ThrowsAsync(expectedException);

        var service = new EventIngestionService(logger, publisherMock.Object);

        // Act
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => service.ReceiveEventAsync(
                "AzureAppService",
                "Critical",
                "Database connection timeout"));

        // Assert
        Assert.Same(expectedException, exception);
    }

    [Fact]
    public async Task ReceiveEventAsync_WhenPublishingIsCancelled_DoesNotReturnEventId()
    {
        // Arrange
        var logger = NullLogger<EventIngestionService>.Instance;
        var publisherMock = new Mock<IEventPublisher>();
        publisherMock
            .Setup(publisher => publisher.PublishAsync(
                It.IsAny<IncidentCreatedEvent>(),
                It.IsAny<CancellationToken>()))
            .Returns((IncidentCreatedEvent _, CancellationToken cancellationToken) =>
                Task.FromCanceled(cancellationToken));

        var service = new EventIngestionService(logger, publisherMock.Object);
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();
        Guid? returnedEventId = null;

        // Act
        async Task InvokeServiceAsync()
        {
            returnedEventId = await service.ReceiveEventAsync(
                "AzureAppService",
                "Critical",
                "Database connection timeout",
                cts.Token);
        }

        // Assert
        await Assert.ThrowsAnyAsync<OperationCanceledException>(InvokeServiceAsync);
        Assert.Null(returnedEventId);
        publisherMock.Verify(
            publisher => publisher.PublishAsync(
                It.IsAny<IncidentCreatedEvent>(),
                cts.Token),
            Times.Once);
    }
}
