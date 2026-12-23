using EventIngestion.RabbitMq.IntegrationTests.Configuration;
using RabbitMQ.Client.Exceptions;
using RabbitMQ.Client;
using Xunit;

namespace EventIngestion.RabbitMq.IntegrationTests;

public class RabbitMqAuthenticationTests
{
    [Fact]
    public async Task ConnectAsync_WithValidPublisherCredentials_ShouldSucceed()
    {
        // Arrange
        var factory = RabbitMqTestConfiguration.CreateConnectionFactory();

        // Act
        await using var connection =
            await factory.CreateConnectionAsync();

        // Assert
        Assert.True(connection.IsOpen);
    }

    [Fact]
    public async Task ConnectAsync_WithValidConsumerCredentials_ShouldSucceed()
    {
        // Arrange
        var factory = RabbitMqTestConfiguration.CreateConsumerConnectionFactory();

        // Act
        await using var connection =
            await factory.CreateConnectionAsync();

        // Assert
        Assert.True(connection.IsOpen);
    }

    [Fact]
    public async Task ConnectAsync_WithInvalidPassword_ShouldFail()
    {
        // Arrange
        var factory =
            RabbitMqTestConfiguration.CreateConnectionFactory();

        factory.Password = Guid.NewGuid().ToString("N");

        // Act
        var exception =
            await Assert.ThrowsAsync<BrokerUnreachableException>(
                async () =>
                {
                    await using var connection =
                        await factory.CreateConnectionAsync();
                });

        // Assert
        Assert.IsType<AuthenticationFailureException>(
            exception.InnerException);
    }
}