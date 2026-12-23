using EventIngestion.RabbitMq.IntegrationTests.Configuration;
using RabbitMQ.Client;
using RabbitMQ.Client.Exceptions;
using Xunit;

namespace EventIngestion.RabbitMq.IntegrationTests;

public class RabbitMqAuthorizationTests
{
    [Fact]
    public async Task BasicGetAsync_WithConsumerCredentials_AllowsReadingIncidentsQueue()
    {
        // Arrange
        var factory =
            RabbitMqTestConfiguration.CreateConsumerConnectionFactory();

        await using var connection =
            await factory.CreateConnectionAsync();

        await using var channel =
            await connection.CreateChannelAsync();

        // Act
        var result = await channel.BasicGetAsync(
            queue: "incidents.queue",
            autoAck: false);

        if (result is not null)
        {
            await channel.BasicNackAsync(
                deliveryTag: result.DeliveryTag,
                multiple: false,
                requeue: true);
        }

        // Assert
        Assert.True(channel.IsOpen);
    }

    [Fact]
    public async Task DeclareQueueAsync_WithConsumerCredentials_ShouldFail()
    {
        // Arrange
        var factory =
            RabbitMqTestConfiguration.CreateConsumerConnectionFactory();

        await using var connection =
            await factory.CreateConnectionAsync();

        await using var channel =
            await connection.CreateChannelAsync();

        // Act
        var exception =
            await Assert.ThrowsAsync<OperationInterruptedException>(
                async () =>
                {
                    await channel.QueueDeclareAsync(
                        queue: $"test.consumer.unauthorized.{Guid.NewGuid():N}",
                        durable: false,
                        exclusive: true,
                        autoDelete: true,
                        arguments: null);
                });

        // Assert
        var shutdownReason = exception.ShutdownReason
            ?? throw new InvalidOperationException(
                "Expected a RabbitMQ shutdown reason.");

        Assert.Equal(403, shutdownReason.ReplyCode);
        Assert.False(channel.IsOpen);
        Assert.True(connection.IsOpen);
    }

    [Fact]
    public async Task PublishAsync_WithConsumerCredentials_ShouldFail()
    {
        // Arrange
        var factory =
            RabbitMqTestConfiguration.CreateConsumerConnectionFactory();

        await using var connection =
            await factory.CreateConnectionAsync();

        await using var channel =
            await connection.CreateChannelAsync(
                new CreateChannelOptions(
                    publisherConfirmationsEnabled: true,
                    publisherConfirmationTrackingEnabled: true));

        var body = System.Text.Encoding.UTF8.GetBytes(
            """{"message":"Consumer publishing authorization test"}""");

        using var timeout =
            new CancellationTokenSource(TimeSpan.FromSeconds(10));

        // Act
        var exception =
            await Assert.ThrowsAnyAsync<OperationInterruptedException>(
                async () =>
                {
                    await channel.BasicPublishAsync(
                        exchange: "incidents.exchange",
                        routingKey: "incident.created",
                        mandatory: true,
                        body: body,
                        cancellationToken: timeout.Token);
                });

        // Assert
        var shutdownReason = exception.ShutdownReason
            ?? throw new InvalidOperationException(
                "Expected a RabbitMQ shutdown reason.");

        Assert.Equal(403, shutdownReason.ReplyCode);
        Assert.False(channel.IsOpen);
        Assert.True(connection.IsOpen);
    }

    [Fact]
    public async Task DeclareQueueAsync_WithPublisherCredentials_ShouldFail()
    {
        // Arrange
        var factory =
            RabbitMqTestConfiguration.CreateConnectionFactory();

        await using var connection =
            await factory.CreateConnectionAsync();

        await using var channel =
            await connection.CreateChannelAsync();

        // Act
        var exception =
            await Assert.ThrowsAsync<OperationInterruptedException>(
                async () =>
                {
                    await channel.QueueDeclareAsync(
                        queue: $"test.unauthorized.{Guid.NewGuid():N}",
                        durable: false,
                        exclusive: true,
                        autoDelete: true,
                        arguments: null);
                });

        // Assert
        var shutdownReason = exception.ShutdownReason;

        Assert.NotNull(shutdownReason);
        Assert.Equal(403, shutdownReason.ReplyCode);

        Assert.False(channel.IsOpen);
        Assert.True(connection.IsOpen);
    }

    [Fact]
    public async Task DeclareQueueAsync_WhenUnauthorized_ShouldNotAffectOtherChannels()
    {
        // Arrange
        var factory =
            RabbitMqTestConfiguration.CreateConnectionFactory();

        await using var connection =
            await factory.CreateConnectionAsync();

        await using var channel =
            await connection.CreateChannelAsync();

        await using var publishingChannel =
         await connection.CreateChannelAsync(
            new CreateChannelOptions(
              publisherConfirmationsEnabled: true,
              publisherConfirmationTrackingEnabled: true));

        // Act
        var exception =
            await Assert.ThrowsAsync<OperationInterruptedException>(
                async () =>
                {
                    await channel.QueueDeclareAsync(
                        queue: $"test.unauthorized.{Guid.NewGuid():N}",
                        durable: false,
                        exclusive: true,
                        autoDelete: true,
                        arguments: null);
                });

        // Assert
        var shutdownReason = exception.ShutdownReason;

        Assert.NotNull(shutdownReason);
        Assert.Equal(403, shutdownReason.ReplyCode);

        Assert.False(channel.IsOpen);
        Assert.True(connection.IsOpen);

        Assert.True(publishingChannel.IsOpen);

        var properties = new BasicProperties
        {
            ContentType = "application/json",
            MessageId = Guid.NewGuid().ToString(),
            Persistent = true
        };

        var body = System.Text.Encoding.UTF8.GetBytes(
            """{"message":"Authorization integration test"}""");

        await publishingChannel.BasicPublishAsync(
            exchange: "incidents.exchange",
            routingKey: "incident.created",
            mandatory: true,
            basicProperties: properties,
            body: body);

        Assert.True(publishingChannel.IsOpen);
    }

    [Fact]
    public async Task PublishAsync_ToUnauthorizedExchange_ShouldFail()
    {
        // Arrange
        var factory =
            RabbitMqTestConfiguration.CreateConnectionFactory();

        await using var connection =
            await factory.CreateConnectionAsync();

        await using var channel =
            await connection.CreateChannelAsync(
                new CreateChannelOptions(
                    publisherConfirmationsEnabled: true,
                    publisherConfirmationTrackingEnabled: true));

        var body = System.Text.Encoding.UTF8.GetBytes(
            """{"message":"Unauthorized publishing test"}""");

        using var timeout =
            new CancellationTokenSource(TimeSpan.FromSeconds(10));

        // Act
        var exception =
            await Assert.ThrowsAnyAsync<OperationInterruptedException>(
                async () =>
                {
                    await channel.BasicPublishAsync(
                        exchange: "",
                        routingKey: "incidents.queue",
                        mandatory: true,
                        body: body,
                        cancellationToken: timeout.Token);
                });

        // Assert
        var shutdownReason = exception.ShutdownReason
            ?? throw new InvalidOperationException(
                "Expected a RabbitMQ shutdown reason.");

        Assert.Equal(403, shutdownReason.ReplyCode);
        Assert.False(channel.IsOpen);
        Assert.True(connection.IsOpen);
    }

}