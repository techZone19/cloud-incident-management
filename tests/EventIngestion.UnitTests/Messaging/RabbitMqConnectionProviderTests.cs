
using EventIngestion.Api.Messaging;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using RabbitMQ.Client;

namespace EventIngestion.UnitTests.Messaging;

public class RabbitMqConnectionProviderTests
{
    private readonly Mock<IConnectionFactory>
        _connectionFactoryMock = new();

    private readonly Mock<IConnection>
        _connectionMock = new();

    public RabbitMqConnectionProviderTests()
    {
        _connectionFactoryMock
            .Setup(factory => factory.CreateConnectionAsync(
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(_connectionMock.Object);
    }

    private RabbitMqConnectionProvider CreateProvider()
    {
        return new RabbitMqConnectionProvider(
            _connectionFactoryMock.Object,
            NullLogger<RabbitMqConnectionProvider>.Instance);
    }

    // Test 1: Lazy initialization
    [Fact]
    public async Task GetConnectionAsync_CreatesConnectionOnlyWhenRequested()
    {
        await using var provider = CreateProvider();

        _connectionFactoryMock.Verify(
            factory => factory.CreateConnectionAsync(
                It.IsAny<CancellationToken>()),
            Times.Never);

        using var cts = new CancellationTokenSource();

        var connection =
            await provider.GetConnectionAsync(cts.Token);

        Assert.Same(_connectionMock.Object, connection);

        _connectionFactoryMock.Verify(
            factory => factory.CreateConnectionAsync(cts.Token),
            Times.Once);
    }

    // Test 2: Connection reuse
    [Fact]
    public async Task GetConnectionAsync_WithMultipleRequests_ReusesConnection()
    {
        await using var provider = CreateProvider();

        var firstConnection =
            await provider.GetConnectionAsync();

        var secondConnection =
            await provider.GetConnectionAsync();

        Assert.Same(firstConnection, secondConnection);

        _connectionFactoryMock.Verify(
            factory => factory.CreateConnectionAsync(
                It.IsAny<CancellationToken>()),
            Times.Once);
    }

    // Test 3: Concurrent initialization
    [Fact]
    public async Task GetConnectionAsync_WithConcurrentRequests_CreatesSingleConnection()
    {
        await using var provider = CreateProvider();

        var connectionCreationStarted =
            new TaskCompletionSource<bool>(
                TaskCreationOptions.RunContinuationsAsynchronously);

        var releaseConnectionCreation =
            new TaskCompletionSource<IConnection>(
                TaskCreationOptions.RunContinuationsAsynchronously);

        var timeout = TimeSpan.FromSeconds(5);

        _connectionFactoryMock
            .Setup(factory => factory.CreateConnectionAsync(
                It.IsAny<CancellationToken>()))
            .Returns((CancellationToken token) =>
            {
                connectionCreationStarted.TrySetResult(true);

                return releaseConnectionCreation.Task
                    .WaitAsync(timeout, token);
            });

        var firstTask = provider.GetConnectionAsync();

        Task<IConnection> secondTask = firstTask;

        try
        {
            await connectionCreationStarted.Task
                .WaitAsync(timeout);

            secondTask = provider.GetConnectionAsync();

            Assert.False(secondTask.IsCompleted);

            _connectionFactoryMock.Verify(
                factory => factory.CreateConnectionAsync(
                    It.IsAny<CancellationToken>()),
                Times.Once);
        }
        finally
        {
            releaseConnectionCreation.TrySetResult(
                _connectionMock.Object);

            await Task.WhenAll(firstTask, secondTask)
                .WaitAsync(timeout);
        }

        Assert.Same(await firstTask, await secondTask);

        _connectionFactoryMock.Verify(
            factory => factory.CreateConnectionAsync(
                It.IsAny<CancellationToken>()),
            Times.Once);
    }

    // Test 4: Initial connection failure
    [Fact]
    public async Task GetConnectionAsync_WhenCreationFails_AllowsSubsequentAttempt()
    {
        await using var provider = CreateProvider();

        var expectedException =
            new InvalidOperationException(
                "Simulated connection failure");

        _connectionFactoryMock
            .SetupSequence(factory =>
                factory.CreateConnectionAsync(
                    It.IsAny<CancellationToken>()))
            .ThrowsAsync(expectedException)
            .ReturnsAsync(_connectionMock.Object);

        var actualException =
            await Assert.ThrowsAsync<InvalidOperationException>(
                () => provider.GetConnectionAsync());

        Assert.Same(expectedException, actualException);

        using var cts = new CancellationTokenSource(
            TimeSpan.FromSeconds(5));

        var connection =
            await provider.GetConnectionAsync(cts.Token);

        Assert.Same(_connectionMock.Object, connection);

        _connectionFactoryMock.Verify(
            factory => factory.CreateConnectionAsync(
                It.IsAny<CancellationToken>()),
            Times.Exactly(2));
    }

    // Test 5: Resource disposal
    [Fact]
    public async Task DisposeAsync_WithCreatedConnection_DisposesConnection()
    {
        var provider = CreateProvider();

        _connectionMock
            .Setup(connection => connection.DisposeAsync())
            .Returns(ValueTask.CompletedTask);

        try
        {
            await provider.GetConnectionAsync();
        }
        finally
        {
            await provider.DisposeAsync();
        }

        _connectionMock.Verify(
            connection => connection.DisposeAsync(),
            Times.Once);
    }
}
