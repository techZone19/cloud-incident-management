
using CloudIncidentManagement.Contracts.Events;
using EventIngestion.Api.Messaging;
using MassTransit;
using Microsoft.Extensions.Logging;
using Moq;

namespace EventIngestion.UnitTests.Messaging;

public sealed class MassTransitEventPublisherTests
{
    private readonly Mock<IPublishEndpoint> _publishEndpointMock = new();

    private readonly Mock<ILogger<MassTransitEventPublisher>> _loggerMock = new();

    private MassTransitEventPublisher CreateSut()
    {
        _loggerMock
            .Setup(logger => logger.IsEnabled(LogLevel.Information))
            .Returns(true);

        return new MassTransitEventPublisher(
            _publishEndpointMock.Object,
            _loggerMock.Object);
    }

    [Fact]
    public async Task PublishAsync_ShouldPublishIncidentEvent()
    {
        // Arrange
        var incidentEvent = CreateIncidentEvent();

        SetupSuccessfulPublish();

        // Act
        await CreateSut().PublishAsync(incidentEvent);

        // Assert
        _publishEndpointMock.Verify(
            endpoint => endpoint.Publish(
                It.Is<IncidentCreatedEvent>(
                    message => ReferenceEquals(message, incidentEvent)),
                It.IsAny<IPipe<PublishContext<IncidentCreatedEvent>>>(),
                It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task PublishAsync_ShouldSetMessageIdFromEventId()
    {
        // Arrange
        var incidentEvent = CreateIncidentEvent();
        var publishContext = CreatePublishContextMock();

        SetupPublishPipe(publishContext.Object);

        // Act
        await CreateSut().PublishAsync(incidentEvent);

        // Assert
        Assert.Equal(
            incidentEvent.EventId,
            publishContext.Object.MessageId);
    }

    [Fact]
    public async Task PublishAsync_ShouldSetCorrelationIdFromEventId()
    {
        // Arrange
        var incidentEvent = CreateIncidentEvent();
        var publishContext = CreatePublishContextMock();

        SetupPublishPipe(publishContext.Object);

        // Act
        await CreateSut().PublishAsync(incidentEvent);

        // Assert
        Assert.Equal(
            incidentEvent.EventId,
            publishContext.Object.CorrelationId);
    }

    [Fact]
    public async Task PublishAsync_ShouldForwardCancellationToken()
    {
        // Arrange
        var incidentEvent = CreateIncidentEvent();

        using var cts = new CancellationTokenSource();
        var cancellationToken = cts.Token;

        SetupSuccessfulPublish();

        // Act
        await CreateSut().PublishAsync(
            incidentEvent,
            cancellationToken);

        // Assert
        _publishEndpointMock.Verify(
            endpoint => endpoint.Publish(
                It.IsAny<IncidentCreatedEvent>(),
                It.IsAny<IPipe<PublishContext<IncidentCreatedEvent>>>(),
                cancellationToken),
            Times.Once);
    }

    [Fact]
    public async Task PublishAsync_ShouldThrow_WhenEventIsNull()
    {
        // Arrange
        var sut = CreateSut();

        // Act & Assert
        await Assert.ThrowsAsync<ArgumentNullException>(
            () => sut.PublishAsync(null!));

        _publishEndpointMock.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task PublishAsync_ShouldPropagatePublishingException()
    {
        // Arrange
        var incidentEvent = CreateIncidentEvent();
        var expectedException =
            new InvalidOperationException("Publishing failed.");

        _publishEndpointMock
            .Setup(endpoint => endpoint.Publish(
                It.IsAny<IncidentCreatedEvent>(),
                It.IsAny<IPipe<PublishContext<IncidentCreatedEvent>>>(),
                It.IsAny<CancellationToken>()))
            .Returns(Task.FromException(expectedException));

        // Act
        var actualException =
            await Assert.ThrowsAsync<InvalidOperationException>(
                () => CreateSut().PublishAsync(incidentEvent));

        // Assert
        Assert.Same(expectedException, actualException);
    }

    private void SetupSuccessfulPublish()
    {
        _publishEndpointMock
            .Setup(endpoint => endpoint.Publish(
                It.IsAny<IncidentCreatedEvent>(),
                It.IsAny<IPipe<PublishContext<IncidentCreatedEvent>>>(),
                It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
    }

    private void SetupPublishPipe(
        PublishContext<IncidentCreatedEvent> publishContext)
    {
        _publishEndpointMock
            .Setup(endpoint => endpoint.Publish(
                It.IsAny<IncidentCreatedEvent>(),
                It.IsAny<IPipe<PublishContext<IncidentCreatedEvent>>>(),
                It.IsAny<CancellationToken>()))
            .Returns((
                IncidentCreatedEvent message,
                IPipe<PublishContext<IncidentCreatedEvent>> publishPipe,
                CancellationToken cancellationToken) =>
                publishPipe.Send(publishContext));
    }

    private static Mock<PublishContext<IncidentCreatedEvent>>
        CreatePublishContextMock()
    {
        var contextMock =
            new Mock<PublishContext<IncidentCreatedEvent>>();

        contextMock.SetupProperty(context => context.MessageId);
        contextMock.SetupProperty(context => context.CorrelationId);

        return contextMock;
    }

    private static IncidentCreatedEvent CreateIncidentEvent()
    {
        return new IncidentCreatedEvent(
            EventId: Guid.NewGuid(),
            Source: "PaymentService",
            Severity: "High",
            Message: "Payment processing failure",
            OccurredAtUtc: DateTimeOffset.UtcNow);
    }
}
