
using EventIngestion.Api.Messaging;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using RabbitMQ.Client;

namespace EventIngestion.UnitTests.Messaging;

public class RabbitMqChannelProviderTests
{
    private readonly Mock<IRabbitMqConnectionProvider>
        _connectionProviderMock = new();

    private readonly Mock<IConnection>
        _connectionMock = new();

    private readonly Mock<IChannel>
        _channelMock = new();

    public RabbitMqChannelProviderTests()
    {
        _channelMock
            .SetupGet(channel => channel.IsOpen)
            .Returns(true);

        _connectionProviderMock
            .Setup(provider => provider.GetConnectionAsync(
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(_connectionMock.Object);

        _connectionMock
            .Setup(connection => connection.CreateChannelAsync(
                It.IsAny<CreateChannelOptions>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(_channelMock.Object);
    }

    private RabbitMqChannelProvider CreateProvider()
    {
        return new RabbitMqChannelProvider(
            _connectionProviderMock.Object,
            NullLogger<RabbitMqChannelProvider>.Instance);
    }

    [Fact]
    public async Task ExecuteAsync_WithValidOperation_ExecutesExactlyOnce()
    {
        // Arrange
        await using var provider = CreateProvider();

        var operationMock =
            new Mock<Func<IChannel, CancellationToken, Task>>();

        using var cts = new CancellationTokenSource();

        operationMock
            .Setup(operation => operation(
                _channelMock.Object, cts.Token))
            .Returns(Task.CompletedTask);

        // Act
        await provider.ExecuteAsync(
            operationMock.Object, cts.Token);

        // Assert
        operationMock.Verify(operation => operation(
            _channelMock.Object, cts.Token),
            Times.Once);

        _connectionProviderMock.Verify(
            connectionProvider =>
                connectionProvider.GetConnectionAsync(cts.Token),
            Times.Once);

        _connectionMock.Verify(
            connection => connection.CreateChannelAsync(
                It.IsAny<CreateChannelOptions>(),
                cts.Token),
            Times.Once);
    }

    [Fact]
    public async Task ExecuteAsync_WithMultipleOperations_ReusesChannel()
    {
        // Arrange
        await using var provider = CreateProvider();

        var operationMock =
            new Mock<Func<IChannel, CancellationToken, Task>>();

        operationMock
            .Setup(operation => operation(
                It.IsAny<IChannel>(),
                It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        // Act
        await provider.ExecuteAsync(operationMock.Object);
        await provider.ExecuteAsync(operationMock.Object);

        // Assert
        operationMock.Verify(operation => operation(
            _channelMock.Object,
            CancellationToken.None),
            Times.Exactly(2));

        _connectionProviderMock.Verify(
            connectionProvider =>
                connectionProvider.GetConnectionAsync(
                    It.IsAny<CancellationToken>()),
            Times.Once);

        _connectionMock.Verify(
            connection => connection.CreateChannelAsync(
                It.IsAny<CreateChannelOptions>(),
                It.IsAny<CancellationToken>()),
            Times.Once);
    }


    [Fact]
    public async Task ExecuteAsync_WithConcurrentOperations_SerializesExecution()
    {
        // Arrange
        await using var provider = CreateProvider();

        var firstOperationStarted = new TaskCompletionSource<bool>(
            TaskCreationOptions.RunContinuationsAsynchronously);

        var releaseFirstOperation = new TaskCompletionSource<bool>(
            TaskCreationOptions.RunContinuationsAsynchronously);

        var secondOperationStarted = new TaskCompletionSource<bool>(
            TaskCreationOptions.RunContinuationsAsynchronously);

        var timeout = TimeSpan.FromSeconds(5);

        var firstOperationCount = 0;
        var secondOperationCount = 0;

        // Act
        var firstTask = provider.ExecuteAsync(async (channel, token) =>
        {
            Assert.Same(_channelMock.Object, channel);

            Interlocked.Increment(ref firstOperationCount);

            firstOperationStarted.TrySetResult(true);

            await releaseFirstOperation.Task.WaitAsync(timeout, token);
        });

        Task secondTask = Task.CompletedTask;

        try
        {
            await firstOperationStarted.Task.WaitAsync(timeout);

            secondTask = provider.ExecuteAsync((channel, token) =>
            {
                Assert.Same(_channelMock.Object, channel);

                Interlocked.Increment(ref secondOperationCount);

                secondOperationStarted.TrySetResult(true);

                return Task.CompletedTask;
            });

            // Assert: second operation must still be waiting
            Assert.False(secondOperationStarted.Task.IsCompleted);
            Assert.False(secondTask.IsCompleted);
        }
        finally
        {
            releaseFirstOperation.TrySetResult(true);

            await Task.WhenAll(firstTask, secondTask)
                .WaitAsync(timeout);
        }

        // Assert: both operations completed exactly once
        Assert.True(secondOperationStarted.Task.IsCompletedSuccessfully);

        Assert.Equal(1, firstOperationCount);
        Assert.Equal(1, secondOperationCount);

        _connectionMock.Verify(
            connection => connection.CreateChannelAsync(
                It.IsAny<CreateChannelOptions>(),
                It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task ExecuteAsync_WithNullOperation_ThrowsArgumentNullException()
    {
        await using var provider = CreateProvider();

        await Assert.ThrowsAsync<ArgumentNullException>(
            () => provider.ExecuteAsync(null!));

        _connectionProviderMock.Verify(
            connectionProvider =>
                connectionProvider.GetConnectionAsync(
                    It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task ExecuteAsync_WithClosedChannel_ThrowsInvalidOperationException()
    {
        _channelMock
            .SetupGet(channel => channel.IsOpen)
            .Returns(false);

        await using var provider = CreateProvider();

        var operationMock =
            new Mock<Func<IChannel, CancellationToken, Task>>();

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => provider.ExecuteAsync(operationMock.Object));

        operationMock.Verify(operation => operation(
            It.IsAny<IChannel>(),
            It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task ExecuteAsync_WhenOperationFails_ReleasesSemaphore()
    {
        await using var provider = CreateProvider();

        var expectedException =
            new InvalidOperationException("Simulated operation failure");

        var actualException =
            await Assert.ThrowsAsync<InvalidOperationException>(
                () => provider.ExecuteAsync(
                    (channel, token) =>
                        Task.FromException(expectedException)));

        Assert.Same(expectedException, actualException);

        var operationMock =
            new Mock<Func<IChannel, CancellationToken, Task>>();

        operationMock
            .Setup(operation => operation(
                It.IsAny<IChannel>(),
                It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        using var cts = new CancellationTokenSource(
            TimeSpan.FromSeconds(5));

        await provider.ExecuteAsync(
            operationMock.Object, cts.Token);

        operationMock.Verify(operation => operation(
            _channelMock.Object, cts.Token),
            Times.Once);

        _connectionMock.Verify(
            connection => connection.CreateChannelAsync(
                It.IsAny<CreateChannelOptions>(),
                It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task ExecuteAsync_WhenWaitingIsCancelled_PreservesSemaphoreOwnership()
    {
        await using var provider = CreateProvider();

        var firstOperationStarted = new TaskCompletionSource<bool>(
            TaskCreationOptions.RunContinuationsAsynchronously);

        var releaseFirstOperation = new TaskCompletionSource<bool>(
            TaskCreationOptions.RunContinuationsAsynchronously);

        var timeout = TimeSpan.FromSeconds(5);

        using var cts = new CancellationTokenSource();

        var cancelledOperationMock =
            new Mock<Func<IChannel, CancellationToken, Task>>();

        var thirdOperationMock =
            new Mock<Func<IChannel, CancellationToken, Task>>();

        thirdOperationMock
            .Setup(operation => operation(
                It.IsAny<IChannel>(),
                It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        var firstTask = provider.ExecuteAsync(async (channel, token) =>
        {
            firstOperationStarted.TrySetResult(true);

            await releaseFirstOperation.Task.WaitAsync(timeout, token);
        });

        Task cancelledTask = Task.CompletedTask;
        Task thirdTask = Task.CompletedTask;

        try
        {
            await firstOperationStarted.Task.WaitAsync(timeout);

            cancelledTask = provider.ExecuteAsync(
                cancelledOperationMock.Object, cts.Token);

            Assert.False(cancelledTask.IsCompleted);

            await cts.CancelAsync();

            await Assert.ThrowsAnyAsync<OperationCanceledException>(
                () => cancelledTask.WaitAsync(timeout));

            cancelledOperationMock.Verify(operation => operation(
                It.IsAny<IChannel>(),
                It.IsAny<CancellationToken>()),
                Times.Never);

            thirdTask = provider.ExecuteAsync(
                thirdOperationMock.Object);

            Assert.False(thirdTask.IsCompleted);

            thirdOperationMock.Verify(operation => operation(
                It.IsAny<IChannel>(),
                It.IsAny<CancellationToken>()),
                Times.Never);
        }
        finally
        {
            releaseFirstOperation.TrySetResult(true);

            await Task.WhenAll(firstTask, thirdTask)
                .WaitAsync(timeout);
        }

        thirdOperationMock.Verify(operation => operation(
            _channelMock.Object,
            CancellationToken.None),
            Times.Once);
    }

    [Fact]
    public async Task DisposeAsync_WithCreatedChannel_DisposesOnlyOwnedChannel()
    {
        var provider = CreateProvider();

        _channelMock
            .Setup(channel => channel.DisposeAsync())
            .Returns(ValueTask.CompletedTask);

        try
        {
            await provider.ExecuteAsync(
                (channel, token) => Task.CompletedTask);
        }
        finally
        {
            await provider.DisposeAsync();
        }

        _channelMock.Verify(
            channel => channel.DisposeAsync(),
            Times.Once);

        _connectionMock.Verify(
            connection => connection.DisposeAsync(),
            Times.Never);

        _connectionMock.Verify(
            connection => connection.Dispose(),
            Times.Never);
    }
}
