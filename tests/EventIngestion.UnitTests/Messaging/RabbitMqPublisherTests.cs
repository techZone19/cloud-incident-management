using System.Text.Json;
using EventIngestion.Api.Configuration;
using EventIngestion.Api.Contracts;
using EventIngestion.Api.Messaging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using RabbitMQ.Client;

namespace EventIngestion.UnitTests.Messaging;

public class RabbitMqPublisherTests
{
    [Fact]
    public async Task PublishAsync_WithValidEvent_PublishesMessage()
    {
        // Arrange
        var channelMock = new Mock<IChannel>();
        var channelProviderMock = new Mock<IRabbitMqChannelProvider>();

        var options = Options.Create(new RabbitMqOptions
        {
            ExchangeName = "incidents.exchange",
            RoutingKey = "incident.created"
        });

        var incidentEvent = new IncidentCreatedEvent(
            Guid.NewGuid(),
            "AzureAppService",
            "Critical",
            "Database connection timeout",
            DateTimeOffset.UtcNow);

        using var cts = new CancellationTokenSource();
        var cancellationToken = cts.Token;

        channelProviderMock
            .Setup(provider => provider.ExecuteAsync(
                It.IsAny<Func<IChannel, CancellationToken, Task>>(),
                It.IsAny<CancellationToken>()))
            .Returns((Func<IChannel, CancellationToken, Task> operation,
                      CancellationToken token) =>
                operation(channelMock.Object, token));

        channelMock
            .Setup(channel => channel.BasicPublishAsync(
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<bool>(),
                It.IsAny<BasicProperties>(),
                It.IsAny<ReadOnlyMemory<byte>>(),
                It.IsAny<CancellationToken>()))
            .Returns(ValueTask.CompletedTask);

        var publisher = new RabbitMqPublisher(
            channelProviderMock.Object,
            options,
            NullLogger<RabbitMqPublisher>.Instance);

        // Act
        await publisher.PublishAsync(
            incidentEvent, cancellationToken);

        // Assert
        channelProviderMock.Verify(
            provider => provider.ExecuteAsync(
                It.IsAny<Func<IChannel, CancellationToken, Task>>(),
                It.IsAny<CancellationToken>()),
            Times.Once);

        channelMock.Verify(channel => channel.BasicPublishAsync(
            "incidents.exchange",
            "incident.created",
            true,
            It.Is<BasicProperties>(properties =>
                properties.ContentType == "application/json" &&
                properties.ContentEncoding == "utf-8" &&
                properties.Persistent &&
                properties.MessageId == incidentEvent.EventId.ToString() &&
                properties.Type == nameof(IncidentCreatedEvent)),
            It.Is<ReadOnlyMemory<byte>>(body =>
                IsExpectedPayload(body, incidentEvent)),
            cancellationToken),
            Times.Once);
    }

    [Fact]
    public async Task PublishAsync_WithNullEvent_ThrowsArgumentNullException()
    {
        // Arrange
        var channelProviderMock = new Mock<IRabbitMqChannelProvider>();

        var publisher = new RabbitMqPublisher(
            channelProviderMock.Object,
            Options.Create(new RabbitMqOptions()),
            NullLogger<RabbitMqPublisher>.Instance);

        // Act & Assert
        await Assert.ThrowsAsync<ArgumentNullException>(
            () => publisher.PublishAsync(null!));

        channelProviderMock.Verify(
            provider => provider.ExecuteAsync(
                It.IsAny<Func<IChannel, CancellationToken, Task>>(),
                It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task PublishAsync_WhenPublishingFails_PropagatesException()
    {
        // Arrange
        var channelMock = new Mock<IChannel>();
        var channelProviderMock = new Mock<IRabbitMqChannelProvider>();

        var expectedException =
            new InvalidOperationException("Simulated publishing failure");

        channelProviderMock
            .Setup(provider => provider.ExecuteAsync(
                It.IsAny<Func<IChannel, CancellationToken, Task>>(),
                It.IsAny<CancellationToken>()))
            .Returns((Func<IChannel, CancellationToken, Task> operation,
                      CancellationToken token) =>
                operation(channelMock.Object, token));

        channelMock
            .Setup(channel => channel.BasicPublishAsync(
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<bool>(),
                It.IsAny<BasicProperties>(),
                It.IsAny<ReadOnlyMemory<byte>>(),
                It.IsAny<CancellationToken>()))
            .Returns(ValueTask.FromException(expectedException));

        var publisher = new RabbitMqPublisher(
            channelProviderMock.Object,
            Options.Create(new RabbitMqOptions
            {
                ExchangeName = "incidents.exchange",
                RoutingKey = "incident.created"
            }),
            NullLogger<RabbitMqPublisher>.Instance);

        var incidentEvent = new IncidentCreatedEvent(
            Guid.NewGuid(),
            "AzureAppService",
            "Critical",
            "Database connection timeout",
            DateTimeOffset.UtcNow);

        // Act
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => publisher.PublishAsync(incidentEvent));

        // Assert
        Assert.Same(expectedException, exception);
    }

    private static bool IsExpectedPayload(
        ReadOnlyMemory<byte> body,
        IncidentCreatedEvent expectedEvent)
    {
        var actualEvent =
            JsonSerializer.Deserialize<IncidentCreatedEvent>(
                body.Span,
                new JsonSerializerOptions(JsonSerializerDefaults.Web));

        return actualEvent == expectedEvent;
    }

    [Fact]
    public async Task PublishAsync_WhenCancelled_PropagatesCancellation()
    {
        // Arrange
        var channelProviderMock = new Mock<IRabbitMqChannelProvider>();

        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        channelProviderMock
            .Setup(provider => provider.ExecuteAsync(
                It.IsAny<Func<IChannel, CancellationToken, Task>>(),
                cts.Token))
            .Returns(Task.FromCanceled(cts.Token));

        var publisher = new RabbitMqPublisher(
            channelProviderMock.Object,
            Options.Create(new RabbitMqOptions()),
            NullLogger<RabbitMqPublisher>.Instance);

        var incidentEvent = new IncidentCreatedEvent(
            Guid.NewGuid(),
            "AzureAppService",
            "Critical",
            "Database connection timeout",
            DateTimeOffset.UtcNow);

        // Act
        var exception =
            await Assert.ThrowsAnyAsync<OperationCanceledException>(
                () => publisher.PublishAsync(incidentEvent, cts.Token));

        // Assert
        Assert.Equal(cts.Token, exception.CancellationToken);

        channelProviderMock.Verify(
            provider => provider.ExecuteAsync(
                It.IsAny<Func<IChannel, CancellationToken, Task>>(),
                cts.Token),
            Times.Once);
    }
}
