using System.Text.Json;
using CloudIncidentManagement.Contracts.Events;
using IncidentProcessing.Worker;
using IncidentProcessing.Worker.Configuration;
using IncidentProcessing.Worker.Messaging;
using IncidentProcessing.Worker.Processing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;
using ProcessingWorker = IncidentProcessing.Worker.Worker;

namespace IncidentProcessing.UnitTests;

public sealed class WorkerTests
{
    [Fact]
    public async Task ExecuteAsync_CreatesAndAsynchronouslyDisposesOneScopePerDelivery()
    {
        var processor = CreateProcessorMock();
        var handler = CreateHandler(processor);
        var scopeFactory = new TestScopeFactory(_ => new TestAsyncScope(handler));
        var channel = CreateChannelMock();
        var deliveriesCompleted = new TaskCompletionSource(
            TaskCreationOptions.RunContinuationsAsynchronously);
        using var worker = CreateWorker(
            scopeFactory,
            async (deliveryHandler, cancellationToken) =>
            {
                await deliveryHandler(channel.Object, CreateDelivery(), cancellationToken);
                await deliveryHandler(channel.Object, CreateDelivery(), cancellationToken);
                deliveriesCompleted.TrySetResult();
                await Task.Delay(Timeout.Infinite, cancellationToken);
            });

        await worker.StartAsync(CancellationToken.None);
        await deliveriesCompleted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await worker.StopAsync(CancellationToken.None);

        Assert.Equal(2, scopeFactory.Scopes.Count);
        Assert.NotSame(scopeFactory.Scopes[0], scopeFactory.Scopes[1]);
        Assert.All(scopeFactory.Scopes, scope => Assert.Equal(1, scope.AsyncDisposeCount));
        Assert.All(scopeFactory.Scopes, scope => Assert.Equal(0, scope.SyncDisposeCount));
        processor.Verify(
            service => service.ProcessAsync(
                It.IsAny<IncidentCreatedEvent>(),
                It.IsAny<CancellationToken>()),
            Times.Exactly(2));
    }

    [Fact]
    public async Task ExecuteAsync_AwaitsAsynchronousScopeDisposal()
    {
        var processor = CreateProcessorMock();
        var handler = CreateHandler(processor);
        var disposalStarted = new TaskCompletionSource(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var allowDisposal = new TaskCompletionSource(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var deliveryCompleted = new TaskCompletionSource(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var scopeFactory = new TestScopeFactory(_ =>
            new TestAsyncScope(
                handler,
                async () =>
                {
                    disposalStarted.TrySetResult();
                    await allowDisposal.Task;
                }));
        var channel = CreateChannelMock();
        using var worker = CreateWorker(
            scopeFactory,
            async (deliveryHandler, cancellationToken) =>
            {
                await deliveryHandler(channel.Object, CreateDelivery(), cancellationToken);
                deliveryCompleted.TrySetResult();
                await Task.Delay(Timeout.Infinite, cancellationToken);
            });

        await worker.StartAsync(CancellationToken.None);
        await disposalStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.False(deliveryCompleted.Task.IsCompleted);

        allowDisposal.TrySetResult();
        await deliveryCompleted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await worker.StopAsync(CancellationToken.None);

        Assert.Equal(1, scopeFactory.Scopes.Single().AsyncDisposeCount);
    }

    [Fact]
    public async Task ExecuteAsync_PropagatesCancellationToHandlerAndDisposesScope()
    {
        var processingStarted = new TaskCompletionSource<CancellationToken>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var processor = CreateProcessorMock();
        processor
            .Setup(service => service.ProcessAsync(
                It.IsAny<IncidentCreatedEvent>(),
                It.IsAny<CancellationToken>()))
            .Returns(async (
                IncidentCreatedEvent _,
                CancellationToken cancellationToken) =>
            {
                processingStarted.TrySetResult(cancellationToken);
                await Task.Delay(Timeout.Infinite, cancellationToken);
            });

        var scopeFactory = new TestScopeFactory(_ =>
            new TestAsyncScope(CreateHandler(processor)));
        var channel = CreateChannelMock();
        using var worker = CreateWorker(
            scopeFactory,
            (deliveryHandler, cancellationToken) =>
                deliveryHandler(channel.Object, CreateDelivery(), cancellationToken));

        await worker.StartAsync(CancellationToken.None);
        var handlerToken = await processingStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));

        await worker.StopAsync(CancellationToken.None);

        Assert.True(handlerToken.CanBeCanceled);
        Assert.True(handlerToken.IsCancellationRequested);
        Assert.Equal(1, scopeFactory.Scopes.Single().AsyncDisposeCount);
    }

    [Fact]
    public async Task ExecuteAsync_PropagatesHandlerFailureAndDisposesScope()
    {
        var failure = new InvalidOperationException("Processing failed.");
        var releaseProcessing = new TaskCompletionSource(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var processor = CreateProcessorMock();
        processor
            .Setup(service => service.ProcessAsync(
                It.IsAny<IncidentCreatedEvent>(),
                It.IsAny<CancellationToken>()))
            .Returns(async (
                IncidentCreatedEvent _,
                CancellationToken _) =>
            {
                await releaseProcessing.Task;
                throw failure;
            });

        var scopeFactory = new TestScopeFactory(_ =>
            new TestAsyncScope(CreateHandler(processor)));
        var channel = CreateChannelMock();
        using var worker = CreateWorker(
            scopeFactory,
            (deliveryHandler, cancellationToken) =>
                deliveryHandler(channel.Object, CreateDelivery(), cancellationToken));

        await worker.StartAsync(CancellationToken.None);
        var execution = worker.ExecuteTask
            ?? throw new InvalidOperationException("Worker execution did not start.");
        releaseProcessing.TrySetResult();

        var actualFailure = await Assert.ThrowsAsync<InvalidOperationException>(
            () => execution);

        Assert.Same(failure, actualFailure);
        Assert.Equal(1, scopeFactory.Scopes.Single().AsyncDisposeCount);
    }

    private static ProcessingWorker CreateWorker(
        TestScopeFactory scopeFactory,
        Func<RabbitMqDeliveryHandler, CancellationToken, Task> subscriptionAttempt)
    {
        var supervisor = new RabbitMqConsumerSupervisor(
            subscriptionAttempt,
            (_, _) => Task.CompletedTask,
            new RabbitMqSupervisorOptions(),
            NullLogger<RabbitMqConsumerSupervisor>.Instance);

        return new ProcessingWorker(supervisor, scopeFactory);
    }

    private static IncidentMessageHandler CreateHandler(
        Mock<IIncidentProcessor> processor)
    {
        var retryPolicy = new IncidentProcessingRetryPolicy(
            Options.Create(new ProcessingRetryOptions
            {
                InitialDelay = TimeSpan.Zero,
                MaxDelay = TimeSpan.Zero
            }),
            NullLogger<IncidentProcessingRetryPolicy>.Instance);

        return new IncidentMessageHandler(
            processor.Object,
            retryPolicy,
            NullLogger<IncidentMessageHandler>.Instance);
    }

    private static Mock<IIncidentProcessor> CreateProcessorMock()
    {
        var processor = new Mock<IIncidentProcessor>();
        processor
            .Setup(service => service.ProcessAsync(
                It.IsAny<IncidentCreatedEvent>(),
                It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        return processor;
    }

    private static Mock<IChannel> CreateChannelMock()
    {
        var channel = new Mock<IChannel>();
        channel
            .Setup(mock => mock.BasicAckAsync(
                It.IsAny<ulong>(),
                It.IsAny<bool>(),
                It.IsAny<CancellationToken>()))
            .Returns(ValueTask.CompletedTask);
        channel
            .Setup(mock => mock.BasicNackAsync(
                It.IsAny<ulong>(),
                It.IsAny<bool>(),
                It.IsAny<bool>(),
                It.IsAny<CancellationToken>()))
            .Returns(ValueTask.CompletedTask);
        return channel;
    }

    private static BasicDeliverEventArgs CreateDelivery()
    {
        var incidentEvent = new IncidentCreatedEvent(
            Guid.NewGuid(),
            "test-source",
            "High",
            "Test incident",
            DateTimeOffset.UtcNow);
        var body = JsonSerializer.SerializeToUtf8Bytes(
            incidentEvent,
            JsonSerializerOptions.Web);

        return new BasicDeliverEventArgs(
            "test-consumer",
            1,
            redelivered: false,
            exchange: "incidents.exchange",
            routingKey: "incident.created",
            new BasicProperties(),
            body);
    }

    private sealed class TestScopeFactory(
        Func<int, TestAsyncScope> createScope) : IServiceScopeFactory
    {
        private int _scopeCount;

        public List<TestAsyncScope> Scopes { get; } = [];

        public IServiceScope CreateScope()
        {
            var scope = createScope(++_scopeCount);
            Scopes.Add(scope);
            return scope;
        }
    }

    private sealed class TestAsyncScope : IServiceScope, IAsyncDisposable
    {
        private readonly Func<Task> _disposeAsync;

        public TestAsyncScope(
            IncidentMessageHandler handler,
            Func<Task>? disposeAsync = null)
        {
            ServiceProvider = new HandlerServiceProvider(handler);
            _disposeAsync = disposeAsync ?? (() => Task.CompletedTask);
        }

        public IServiceProvider ServiceProvider { get; }

        public int AsyncDisposeCount { get; private set; }

        public int SyncDisposeCount { get; private set; }

        public void Dispose()
        {
            SyncDisposeCount++;
        }

        public async ValueTask DisposeAsync()
        {
            AsyncDisposeCount++;
            await _disposeAsync();
        }
    }

    private sealed class HandlerServiceProvider(
        IncidentMessageHandler handler) : IServiceProvider
    {
        public object? GetService(Type serviceType)
        {
            return serviceType == typeof(IncidentMessageHandler)
                ? handler
                : null;
        }
    }
}
