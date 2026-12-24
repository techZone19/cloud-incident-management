using IncidentProcessing.Worker.Messaging;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using RabbitMQ.Client;

namespace IncidentProcessing.UnitTests;

public class RabbitMqConnectionProviderTests
{
    [Fact]
    public async Task GetConnectionAsync_WhenRequested_CreatesInitialConnection()
    {
        var (provider, factory, connection) = CreateProvider();
        await using (provider)
        {
            var actual = await provider.GetConnectionAsync();

            Assert.Same(connection.Object, actual);
            factory.Verify(
                mock => mock.CreateConnectionAsync(
                    It.IsAny<CancellationToken>()),
                Times.Once);
        }
    }

    [Fact]
    public async Task GetConnectionAsync_WhenConnectionIsOpen_ReusesConnection()
    {
        var (provider, factory, connection) = CreateProvider();
        await using (provider)
        {
            var first = await provider.GetConnectionAsync();
            var second = await provider.GetConnectionAsync();

            Assert.Same(first, second);
            factory.Verify(
                mock => mock.CreateConnectionAsync(
                    It.IsAny<CancellationToken>()),
                Times.Once);
        }
    }

    [Fact]
    public async Task GetConnectionAsync_WithConcurrentRequests_CreatesSingleConnection()
    {
        var (provider, factory, connection) = CreateProvider();
        await using (provider)
        {
            var creationStarted = new TaskCompletionSource(
                TaskCreationOptions.RunContinuationsAsynchronously);
            var allowCreation = new TaskCompletionSource<IConnection>(
                TaskCreationOptions.RunContinuationsAsynchronously);

            factory
                .Setup(mock => mock.CreateConnectionAsync(
                    It.IsAny<CancellationToken>()))
                .Returns((CancellationToken token) =>
                {
                    creationStarted.TrySetResult();
                    return allowCreation.Task.WaitAsync(token);
                });

            var first = provider.GetConnectionAsync();
            await creationStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
            var second = provider.GetConnectionAsync();

            Assert.False(second.IsCompleted);

            allowCreation.TrySetResult(connection.Object);
            var results = await Task.WhenAll(first, second)
                .WaitAsync(TimeSpan.FromSeconds(5));

            Assert.Same(results[0], results[1]);
            factory.Verify(
                mock => mock.CreateConnectionAsync(
                    It.IsAny<CancellationToken>()),
                Times.Once);
        }
    }

    [Fact]
    public async Task GetConnectionAsync_WhenConnectionIsClosed_DisposesBeforeReplacement()
    {
        var firstIsOpen = true;
        var firstDisposed = false;
        var firstConnection = new Mock<IConnection>();
        firstConnection
            .SetupGet(mock => mock.IsOpen)
            .Returns(() => firstIsOpen);
        firstConnection
            .Setup(mock => mock.DisposeAsync())
            .Callback(() => firstDisposed = true)
            .Returns(ValueTask.CompletedTask);

        var replacement = new Mock<IConnection>();
        replacement.SetupGet(mock => mock.IsOpen).Returns(true);

        var factory = new Mock<IConnectionFactory>();
        var createCount = 0;
        factory
            .Setup(mock => mock.CreateConnectionAsync(
                It.IsAny<CancellationToken>()))
            .Returns((CancellationToken _) =>
            {
                if (Interlocked.Increment(ref createCount) == 1)
                {
                    return Task.FromResult(firstConnection.Object);
                }

                Assert.True(firstDisposed);
                return Task.FromResult(replacement.Object);
            });

        await using var provider = CreateProvider(factory);

        var original = await provider.GetConnectionAsync();
        firstIsOpen = false;
        var actualReplacement = await provider.GetConnectionAsync();

        Assert.Same(firstConnection.Object, original);
        Assert.Same(replacement.Object, actualReplacement);
        firstConnection.Verify(mock => mock.DisposeAsync(), Times.Once);
        factory.Verify(
            mock => mock.CreateConnectionAsync(
                It.IsAny<CancellationToken>()),
            Times.Exactly(2));
    }

    [Fact]
    public async Task GetConnectionAsync_WhenInitialCreationFails_AllowsAnotherAttempt()
    {
        var (provider, factory, connection) = CreateProvider();
        await using (provider)
        {
            var expected = new InvalidOperationException(
                "Initial connection failed.");
            factory
                .SetupSequence(mock => mock.CreateConnectionAsync(
                    It.IsAny<CancellationToken>()))
                .ThrowsAsync(expected)
                .ReturnsAsync(connection.Object);

            var actual = await Assert.ThrowsAsync<InvalidOperationException>(
                () => provider.GetConnectionAsync());

            Assert.Same(expected, actual);
            Assert.Same(
                connection.Object,
                await provider.GetConnectionAsync());
            factory.Verify(
                mock => mock.CreateConnectionAsync(
                    It.IsAny<CancellationToken>()),
                Times.Exactly(2));
        }
    }

    [Fact]
    public async Task GetConnectionAsync_WhenClosedConnectionCleanupFails_BecomesTerminal()
    {
        var isOpen = true;
        var cleanupFailure = new InvalidOperationException(
            "Connection cleanup failed.");
        var connection = new Mock<IConnection>();
        connection.SetupGet(mock => mock.IsOpen).Returns(() => isOpen);
        connection
            .Setup(mock => mock.DisposeAsync())
            .Returns(ValueTask.FromException(cleanupFailure));

        var factory = new Mock<IConnectionFactory>();
        factory
            .Setup(mock => mock.CreateConnectionAsync(
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(connection.Object);

        var provider = CreateProvider(factory);
        await provider.GetConnectionAsync();
        isOpen = false;

        var terminalFailure =
            await Assert.ThrowsAsync<RabbitMqConnectionLifecycleException>(
                () => provider.GetConnectionAsync());

        Assert.Same(cleanupFailure, terminalFailure.InnerException);
        var subsequentFailure =
            await Assert.ThrowsAsync<RabbitMqConnectionLifecycleException>(
                () => provider.GetConnectionAsync());
        Assert.Same(terminalFailure, subsequentFailure);

        var disposalFailure =
            await Assert.ThrowsAsync<InvalidOperationException>(
                () => provider.DisposeAsync().AsTask());
        Assert.Same(cleanupFailure, disposalFailure);
        factory.Verify(
            mock => mock.CreateConnectionAsync(
                It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task GetConnectionAsync_WhenClosedConnectionCleanupTimesOut_DoesNotReplaceIt()
    {
        var isOpen = true;
        var cleanup = new TaskCompletionSource(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var connection = new Mock<IConnection>();
        connection.SetupGet(mock => mock.IsOpen).Returns(() => isOpen);
        connection
            .Setup(mock => mock.DisposeAsync())
            .Returns(() => new ValueTask(cleanup.Task));

        var factory = new Mock<IConnectionFactory>();
        factory
            .Setup(mock => mock.CreateConnectionAsync(
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(connection.Object);

        var provider = CreateProvider(factory);
        await provider.GetConnectionAsync();
        isOpen = false;

        var terminalFailure =
            await Assert.ThrowsAsync<RabbitMqConnectionLifecycleException>(
                () => provider.GetConnectionAsync());

        Assert.IsType<TimeoutException>(terminalFailure.InnerException);
        cleanup.TrySetResult();

        var subsequentFailure =
            await Assert.ThrowsAsync<RabbitMqConnectionLifecycleException>(
                () => provider.GetConnectionAsync());
        Assert.Same(terminalFailure, subsequentFailure);
        factory.Verify(
            mock => mock.CreateConnectionAsync(
                It.IsAny<CancellationToken>()),
            Times.Once);

        await provider.DisposeAsync();
    }

    [Fact]
    public async Task GetConnectionAsync_WhenCallerCancels_PropagatesCancellation()
    {
        var connection = new Mock<IConnection>();
        connection.SetupGet(mock => mock.IsOpen).Returns(true);
        var creationStarted = new TaskCompletionSource(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var factory = new Mock<IConnectionFactory>();
        factory
            .Setup(mock => mock.CreateConnectionAsync(
                It.IsAny<CancellationToken>()))
            .Returns(async (CancellationToken token) =>
            {
                creationStarted.TrySetResult();
                await Task.Delay(Timeout.InfiniteTimeSpan, token);
                return connection.Object;
            });

        await using var provider = CreateProvider(factory);
        using var cancellationSource = new CancellationTokenSource();

        var acquisition = provider.GetConnectionAsync(cancellationSource.Token);
        await creationStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        cancellationSource.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => acquisition);
        factory.Verify(
            mock => mock.CreateConnectionAsync(
                It.Is<CancellationToken>(token => token.CanBeCanceled)),
            Times.Once);
    }

    [Fact]
    public async Task DisposeAsync_WhenCancellationCallbackFails_StillCompletesAndReportsFailure()
    {
        var connection = new Mock<IConnection>();
        var creationStarted = new TaskCompletionSource(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var callbackFailure = new InvalidOperationException(
            "Cancellation callback failed.");
        var factory = new Mock<IConnectionFactory>();
        factory
            .Setup(mock => mock.CreateConnectionAsync(
                It.IsAny<CancellationToken>()))
            .Returns(async (CancellationToken token) =>
            {
                var pendingCreation = Task.Delay(
                    Timeout.InfiniteTimeSpan, token);

                using var registration = token.Register(
                    () => throw callbackFailure);

                creationStarted.TrySetResult();
                await pendingCreation;
                return connection.Object;
            });

        var provider = CreateProvider(factory);
        var acquisition = provider.GetConnectionAsync();
        await creationStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));

        var disposal = provider.DisposeAsync().AsTask();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => acquisition);

        var disposalFailure = await Assert.ThrowsAnyAsync<Exception>(
            () => disposal.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.Contains(
            "Cancellation callback failed.",
            disposalFailure.ToString());
    }

    [Fact]
    public async Task DisposeAsync_WhenConnectionDisposalFails_ExposesFailure()
    {
        var expected = new InvalidOperationException(
            "Connection disposal failed.");
        var (provider, _, connection) = CreateProvider();
        connection
            .Setup(mock => mock.DisposeAsync())
            .Returns(ValueTask.FromException(expected));

        await provider.GetConnectionAsync();

        var actual = await Assert.ThrowsAsync<InvalidOperationException>(
            () => provider.DisposeAsync().AsTask());

        Assert.Same(expected, actual);
    }

    private static (
        RabbitMqConnectionProvider Provider,
        Mock<IConnectionFactory> Factory,
        Mock<IConnection> Connection) CreateProvider()
    {
        var connection = new Mock<IConnection>();
        connection.SetupGet(mock => mock.IsOpen).Returns(true);

        var factory = new Mock<IConnectionFactory>();
        factory
            .Setup(mock => mock.CreateConnectionAsync(
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(connection.Object);

        return (CreateProvider(factory), factory, connection);
    }

    private static RabbitMqConnectionProvider CreateProvider(
        Mock<IConnectionFactory> factory)
    {
        return new RabbitMqConnectionProvider(
            factory.Object,
            NullLogger<RabbitMqConnectionProvider>.Instance);
    }
}
