using IncidentProcessing.Worker.Configuration;
using IncidentProcessing.Worker.Messaging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;

namespace IncidentProcessing.UnitTests;

public class RabbitMqConsumerTests
{
    [Fact]
    public async Task RunAsync_WhenDeliveryHandlerFails_PropagatesOriginalFailureAndCleansUp()
    {
        var fixture = CreateFixture();
        var expectedException = new InvalidOperationException(
            "Delivery processing failed.");

        var runTask = fixture.Consumer.RunAsync(
            (_, _, _) => Task.FromException(expectedException),
            CancellationToken.None);

        var consumer = await fixture.ConsumerRegistration.Task.WaitAsync(
            TimeSpan.FromSeconds(5));

        await DeliverAsync(consumer, 1);

        var actualException =
            await Assert.ThrowsAsync<RabbitMqDeliveryHandlerException>(
            () => runTask);

        Assert.Same(expectedException, actualException.InnerException);
        VerifyChannelCleanup(fixture.Channel);
    }

    [Fact]
    public async Task RunAsync_WhenCleanupFails_PreservesDeliveryHandlerFailure()
    {
        var fixture = CreateFixture();
        var expectedException = new InvalidOperationException(
            "Delivery processing failed.");

        fixture.Channel
            .Setup(mock => mock.BasicCancelAsync(
                "test-consumer",
                It.IsAny<bool>(),
                It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("Cancel failed."));
        fixture.Channel
            .Setup(mock => mock.DisposeAsync())
            .Returns(ValueTask.FromException(
                new InvalidOperationException("Dispose failed.")));

        var runTask = fixture.Consumer.RunAsync(
            (_, _, _) => Task.FromException(expectedException),
            CancellationToken.None);

        var consumer = await fixture.ConsumerRegistration.Task.WaitAsync(
            TimeSpan.FromSeconds(5));

        await DeliverAsync(consumer, 1);

        var actualException =
            await Assert.ThrowsAsync<RabbitMqConsumerTerminalShutdownException>(
            () => runTask);

        var handlerFailure =
            Assert.IsType<RabbitMqDeliveryHandlerException>(
                actualException.InnerException);
        Assert.Same(expectedException, handlerFailure.InnerException);
        fixture.Channel.Verify(
            mock => mock.BasicCancelAsync(
                "test-consumer",
                It.IsAny<bool>(),
                It.IsAny<CancellationToken>()),
            Times.Once);
        fixture.Channel.Verify(
            mock => mock.DisposeAsync(),
            Times.Once);

        var subsequentRun = fixture.Consumer.RunAsync(
            (_, _, _) => Task.CompletedTask,
            CancellationToken.None);
        var subsequentFailure =
            await Assert.ThrowsAsync<RabbitMqConsumerTerminalShutdownException>(
                () => subsequentRun);

        Assert.Same(actualException, subsequentFailure);
        fixture.ConnectionProvider.Verify(
            provider => provider.GetConnectionAsync(
                It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task RunAsync_WhenShutdownIsCancelled_CleansUpChannel()
    {
        var fixture = CreateFixture();
        using var cancellationSource = new CancellationTokenSource();

        var runTask = fixture.Consumer.RunAsync(
            (_, _, _) => Task.CompletedTask,
            cancellationSource.Token);

        var consumer = await fixture.ConsumerRegistration.Task.WaitAsync(
            TimeSpan.FromSeconds(5));

        fixture.Channel
            .Setup(mock => mock.BasicCancelAsync(
                "test-consumer",
                It.IsAny<bool>(),
                It.IsAny<CancellationToken>()))
            .Returns((string tag, bool _, CancellationToken token) =>
                consumer.HandleBasicCancelOkAsync(tag, token));
        fixture.Channel
            .Setup(mock => mock.DisposeAsync())
            .Returns(() => new ValueTask(RaiseChannelShutdownAsync(
                fixture,
                CreateShutdown(
                    ShutdownInitiator.Application,
                    200,
                    "Normal shutdown"))));

        cancellationSource.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => runTask);

        VerifyChannelCleanup(fixture.Channel);
    }

    [Fact]
    public async Task RunAsync_WhenChannelShutsDownWhileIdle_PreservesBrokerReason()
    {
        var fixture = CreateFixture();
        var shutdown = CreateShutdown(
            ShutdownInitiator.Peer,
            404,
            "NOT_FOUND");

        var runTask = fixture.Consumer.RunAsync(
            (_, _, _) => Task.CompletedTask,
            CancellationToken.None);

        await fixture.ConsumerRegistration.Task.WaitAsync(
            TimeSpan.FromSeconds(5));
        await RaiseChannelShutdownAsync(fixture, shutdown);

        var failure = await Assert.ThrowsAsync<RabbitMqChannelShutdownException>(
            () => runTask);

        Assert.Equal(ShutdownInitiator.Peer, failure.Initiator);
        Assert.Equal((ushort)404, failure.ReplyCode);
        Assert.Equal("NOT_FOUND", failure.ReplyText);
        fixture.Channel.Verify(
            mock => mock.BasicCancelAsync(
                It.IsAny<string>(),
                It.IsAny<bool>(),
                It.IsAny<CancellationToken>()),
            Times.Never);
        fixture.Channel.Verify(mock => mock.DisposeAsync(), Times.Once);
    }

    [Fact]
    public async Task RunAsync_WhenBrokerCancelsSubscriptionWhileIdle_StopsWithoutCancellingAgain()
    {
        var fixture = CreateFixture();

        var runTask = fixture.Consumer.RunAsync(
            (_, _, _) => Task.CompletedTask,
            CancellationToken.None);

        var consumer = await fixture.ConsumerRegistration.Task.WaitAsync(
            TimeSpan.FromSeconds(5));

        await consumer.HandleBasicCancelAsync(
            "broker-cancelled-consumer",
            CancellationToken.None);

        var failure =
            await Assert.ThrowsAsync<RabbitMqConsumerCancelledException>(
                () => runTask);

        Assert.Contains(
            "broker-cancelled-consumer",
            failure.ConsumerTags);
        fixture.Channel.Verify(
            mock => mock.BasicCancelAsync(
                It.IsAny<string>(),
                It.IsAny<bool>(),
                It.IsAny<CancellationToken>()),
            Times.Never);
        fixture.Channel.Verify(mock => mock.DisposeAsync(), Times.Once);
    }

    [Fact]
    public async Task RunAsync_WhenChannelShutdownCleanupFails_PreservesShutdownDetails()
    {
        var fixture = CreateFixture();
        var shutdown = CreateShutdown(
            ShutdownInitiator.Peer,
            541,
            "INTERNAL_ERROR");
        fixture.Channel
            .Setup(mock => mock.DisposeAsync())
            .Returns(ValueTask.FromException(
                new InvalidOperationException("Channel cleanup failed.")));

        var runTask = fixture.Consumer.RunAsync(
            (_, _, _) => Task.CompletedTask,
            CancellationToken.None);

        await fixture.ConsumerRegistration.Task.WaitAsync(
            TimeSpan.FromSeconds(5));
        await RaiseChannelShutdownAsync(fixture, shutdown);

        var terminalFailure =
            await Assert.ThrowsAsync<RabbitMqConsumerTerminalShutdownException>(
                () => runTask);
        var shutdownFailure =
            Assert.IsType<RabbitMqChannelShutdownException>(
                terminalFailure.InnerException);

        Assert.Equal((ushort)541, shutdownFailure.ReplyCode);
        Assert.Equal("INTERNAL_ERROR", shutdownFailure.ReplyText);
    }

    [Fact]
    public async Task RunAsync_WhenDeliveryArrivesAfterShutdownCancellation_DoesNotSignalHandlerFailure()
    {
        var fixture = CreateFixture();
        using var cancellationSource = new CancellationTokenSource();
        var processingAttempts = 0;

        var runTask = fixture.Consumer.RunAsync(
            (_, _, _) =>
            {
                processingAttempts++;
                return Task.CompletedTask;
            },
            cancellationSource.Token);

        var consumer = await fixture.ConsumerRegistration.Task.WaitAsync(
            TimeSpan.FromSeconds(5));

        cancellationSource.Cancel();

        await DeliverAsync(consumer, 1);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => runTask);

        Assert.Equal(0, processingAttempts);
        VerifyChannelCleanup(fixture.Channel);
    }

    [Fact]
    public async Task RunAsync_WhenActiveHandlerCompletesDuringDrain_DisposesChannelAfterCompletion()
    {
        var fixture = CreateFixture(TimeSpan.FromSeconds(5));
        using var cancellationSource = new CancellationTokenSource();
        var handlerStarted = new TaskCompletionSource(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var subscriptionCancelled = new TaskCompletionSource(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseHandler = new TaskCompletionSource(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var handlerCompleted = false;

        fixture.Channel
            .Setup(mock => mock.BasicCancelAsync(
                "test-consumer",
                It.IsAny<bool>(),
                It.IsAny<CancellationToken>()))
            .Callback(() => subscriptionCancelled.TrySetResult())
            .Returns(Task.CompletedTask);
        fixture.Channel
            .Setup(mock => mock.DisposeAsync())
            .Callback(() => Assert.True(handlerCompleted))
            .Returns(ValueTask.CompletedTask);

        var runTask = fixture.Consumer.RunAsync(
            async (_, _, processingToken) =>
            {
                Assert.False(processingToken.IsCancellationRequested);
                handlerStarted.TrySetResult();
                await releaseHandler.Task;
                Assert.False(processingToken.IsCancellationRequested);
                handlerCompleted = true;
            },
            cancellationSource.Token);

        var consumer = await fixture.ConsumerRegistration.Task.WaitAsync(
            TimeSpan.FromSeconds(5));
        var deliveryTask = DeliverAsync(consumer, 1);
        await handlerStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));

        cancellationSource.Cancel();
        await subscriptionCancelled.Task.WaitAsync(TimeSpan.FromSeconds(5));
        releaseHandler.TrySetResult();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => runTask);
        await deliveryTask;

        Assert.True(handlerCompleted);
        VerifyChannelCleanup(fixture.Channel);
    }

    [Fact]
    public async Task RunAsync_WhenDrainTimeoutExpires_CancelsActiveProcessing()
    {
        var fixture = CreateFixture(TimeSpan.Zero);
        using var cancellationSource = new CancellationTokenSource();
        var handlerStarted = new TaskCompletionSource(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var processingCancelled = new TaskCompletionSource(
            TaskCreationOptions.RunContinuationsAsynchronously);

        var runTask = fixture.Consumer.RunAsync(
            async (_, _, processingToken) =>
            {
                handlerStarted.TrySetResult();

                try
                {
                    await Task.Delay(Timeout.InfiniteTimeSpan, processingToken);
                }
                catch (OperationCanceledException)
                    when (processingToken.IsCancellationRequested)
                {
                    processingCancelled.TrySetResult();
                    throw;
                }
            },
            cancellationSource.Token);

        var consumer = await fixture.ConsumerRegistration.Task.WaitAsync(
            TimeSpan.FromSeconds(5));
        var deliveryTask = DeliverAsync(consumer, 1);
        await handlerStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));

        cancellationSource.Cancel();

        await processingCancelled.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => runTask);
        await deliveryTask;

        VerifyChannelCleanup(fixture.Channel);
    }

    [Fact]
    public async Task RunAsync_WhenCancellationCallbackFails_ObservesFailureAndCleansUp()
    {
        var fixture = CreateFixture(TimeSpan.Zero);
        using var cancellationSource = new CancellationTokenSource();
        var handlerStarted = new TaskCompletionSource(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var callbackInvoked = new TaskCompletionSource(
            TaskCreationOptions.RunContinuationsAsynchronously);

        var runTask = fixture.Consumer.RunAsync(
            async (_, _, processingToken) =>
            {
                var pendingProcessing = Task.Delay(
                    Timeout.InfiniteTimeSpan, processingToken);

                using var registration = processingToken.Register(() =>
                {
                    callbackInvoked.TrySetResult();
                    throw new InvalidOperationException(
                        "Cancellation callback failed.");
                });

                handlerStarted.TrySetResult();
                await pendingProcessing;
            },
            cancellationSource.Token);

        var consumer = await fixture.ConsumerRegistration.Task.WaitAsync(
            TimeSpan.FromSeconds(5));
        var deliveryTask = DeliverAsync(consumer, 1);
        await handlerStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));

        cancellationSource.Cancel();

        await callbackInvoked.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => runTask);
        await deliveryTask;

        VerifyChannelCleanup(fixture.Channel);
    }

    [Fact]
    public async Task RunAsync_WhenHandlerIgnoresCancellation_PreventsOverlappingSubscription()
    {
        var fixture = CreateFixture(TimeSpan.Zero);
        using var firstCancellation = new CancellationTokenSource();
        var handlerStarted = new TaskCompletionSource(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseHandler = new TaskCompletionSource(
            TaskCreationOptions.RunContinuationsAsynchronously);

        var firstRun = fixture.Consumer.RunAsync(
            async (_, _, _) =>
            {
                handlerStarted.TrySetResult();
                await releaseHandler.Task;
            },
            firstCancellation.Token);

        var firstConsumer = await fixture.ConsumerRegistration.Task.WaitAsync(
            TimeSpan.FromSeconds(5));
        var deliveryTask = DeliverAsync(firstConsumer, 1);
        await handlerStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));

        firstCancellation.Cancel();

        var terminalFailure =
            await Assert.ThrowsAsync<RabbitMqConsumerTerminalShutdownException>(
                () => firstRun);
        Assert.IsAssignableFrom<OperationCanceledException>(
            terminalFailure.InnerException);

        var secondRun = fixture.Consumer.RunAsync(
            (_, _, _) => Task.CompletedTask,
            CancellationToken.None);
        var secondFailure =
            await Assert.ThrowsAsync<RabbitMqConsumerTerminalShutdownException>(
                () => secondRun);

        Assert.Same(terminalFailure, secondFailure);
        fixture.ConnectionProvider.Verify(
            provider => provider.GetConnectionAsync(
                It.IsAny<CancellationToken>()),
            Times.Once);

        releaseHandler.TrySetResult();
        await deliveryTask;
    }

    [Fact]
    public async Task RunAsync_AfterHandlerFailure_DoesNotProcessFurtherDeliveries()
    {
        var fixture = CreateFixture();
        var processingAttempts = 0;

        var runTask = fixture.Consumer.RunAsync(
            (_, _, _) =>
            {
                processingAttempts++;
                return Task.FromException(
                    new InvalidOperationException("Delivery processing failed."));
            },
            CancellationToken.None);

        var consumer = await fixture.ConsumerRegistration.Task.WaitAsync(
            TimeSpan.FromSeconds(5));

        await DeliverAsync(consumer, 1);

        await Assert.ThrowsAsync<RabbitMqDeliveryHandlerException>(
            () => runTask);

        await DeliverAsync(consumer, 2);

        Assert.Equal(1, processingAttempts);
        VerifyChannelCleanup(fixture.Channel);
    }

    private static ConsumerFixture CreateFixture(
        TimeSpan? processingDrainTimeout = null)
    {
        var consumerRegistration = new TaskCompletionSource<IAsyncBasicConsumer>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var secondConsumerRegistration =
            new TaskCompletionSource<IAsyncBasicConsumer>(
                TaskCreationOptions.RunContinuationsAsynchronously);
        var channelShutdownHandlers =
            new List<AsyncEventHandler<ShutdownEventArgs>>();
        var registrationCount = 0;

        var channel = new Mock<IChannel>();
        channel
            .SetupAdd(mock => mock.ChannelShutdownAsync +=
                It.IsAny<AsyncEventHandler<ShutdownEventArgs>>())
            .Callback<AsyncEventHandler<ShutdownEventArgs>>(
                handler => channelShutdownHandlers.Add(handler));
        channel
            .SetupRemove(mock => mock.ChannelShutdownAsync -=
                It.IsAny<AsyncEventHandler<ShutdownEventArgs>>())
            .Callback<AsyncEventHandler<ShutdownEventArgs>>(
                handler => channelShutdownHandlers.Remove(handler));
        channel
            .Setup(mock => mock.BasicQosAsync(
                0,
                10,
                false,
                It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        channel
            .Setup(mock => mock.BasicConsumeAsync(
                "incidents.queue",
                false,
                It.IsAny<string>(),
                It.IsAny<bool>(),
                It.IsAny<bool>(),
                It.IsAny<IDictionary<string, object?>>(),
                It.IsAny<IAsyncBasicConsumer>(),
                It.IsAny<CancellationToken>()))
            .Callback((
                string _,
                bool _,
                string _,
                bool _,
                bool _,
                IDictionary<string, object?>? _,
                IAsyncBasicConsumer registeredConsumer,
                CancellationToken _) =>
            {
                if (Interlocked.Increment(ref registrationCount) == 1)
                {
                    consumerRegistration.TrySetResult(registeredConsumer);
                }
                else
                {
                    secondConsumerRegistration.TrySetResult(registeredConsumer);
                }
            })
            .ReturnsAsync("test-consumer");
        channel
            .Setup(mock => mock.BasicCancelAsync(
                "test-consumer",
                It.IsAny<bool>(),
                It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        channel
            .Setup(mock => mock.DisposeAsync())
            .Returns(ValueTask.CompletedTask);

        var connection = new Mock<IConnection>();
        connection
            .Setup(mock => mock.CreateChannelAsync(
                It.IsAny<CreateChannelOptions>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(channel.Object);

        var connectionProvider = new Mock<IRabbitMqConnectionProvider>();
        connectionProvider
            .Setup(provider => provider.GetConnectionAsync(
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(connection.Object);

        var consumer = new RabbitMqConsumer(
            connectionProvider.Object,
            Options.Create(new RabbitMqOptions
            {
                QueueName = "incidents.queue",
                PrefetchCount = 10,
                ProcessingDrainTimeout =
                    processingDrainTimeout ?? TimeSpan.FromSeconds(10)
            }),
            NullLogger<RabbitMqConsumer>.Instance);

        return new ConsumerFixture(
            channel,
            consumerRegistration,
            secondConsumerRegistration,
            channelShutdownHandlers,
            connectionProvider,
            consumer);
    }

    private static Task RaiseChannelShutdownAsync(
        ConsumerFixture fixture,
        ShutdownEventArgs shutdown)
    {
        return Task.WhenAll(
            fixture.ChannelShutdownHandlers.Select(
                handler => handler(fixture.Channel.Object, shutdown)));
    }

    private static ShutdownEventArgs CreateShutdown(
        ShutdownInitiator initiator,
        ushort replyCode,
        string replyText)
    {
        return new ShutdownEventArgs(
            initiator,
            replyCode,
            replyText,
            new InvalidOperationException("Broker initiated channel shutdown."),
            CancellationToken.None);
    }

    private static Task DeliverAsync(
        IAsyncBasicConsumer consumer,
        ulong deliveryTag)
    {
        return consumer.HandleBasicDeliverAsync(
            "test-consumer",
            deliveryTag,
            redelivered: false,
            exchange: "incidents.exchange",
            routingKey: "incident.created",
            new BasicProperties(),
            new byte[] { 1, 2, 3 },
            CancellationToken.None);
    }

    private static void VerifyChannelCleanup(Mock<IChannel> channel)
    {
        channel.Verify(
            mock => mock.BasicCancelAsync(
                "test-consumer",
                It.IsAny<bool>(),
                It.IsAny<CancellationToken>()),
            Times.Once);
        channel.Verify(
            mock => mock.DisposeAsync(),
            Times.Once);
    }

    private sealed record ConsumerFixture(
        Mock<IChannel> Channel,
        TaskCompletionSource<IAsyncBasicConsumer> ConsumerRegistration,
        TaskCompletionSource<IAsyncBasicConsumer> SecondConsumerRegistration,
        List<AsyncEventHandler<ShutdownEventArgs>> ChannelShutdownHandlers,
        Mock<IRabbitMqConnectionProvider> ConnectionProvider,
        RabbitMqConsumer Consumer);
}
