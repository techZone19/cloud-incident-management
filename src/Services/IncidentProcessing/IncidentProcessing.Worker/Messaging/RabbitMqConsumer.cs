using System.Runtime.ExceptionServices;
using IncidentProcessing.Worker.Configuration;
using Microsoft.Extensions.Options;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;

namespace IncidentProcessing.Worker.Messaging;

public delegate Task RabbitMqDeliveryHandler(
    IChannel channel,
    BasicDeliverEventArgs delivery,
    CancellationToken cancellationToken);

public sealed class RabbitMqConsumer
{
    private static readonly TimeSpan SubscriptionCleanupTimeout =
        TimeSpan.FromSeconds(5);
    private static readonly TimeSpan ProcessingCancellationTimeout =
        TimeSpan.FromSeconds(5);
    private static readonly TimeSpan ChannelDisposalTimeout =
        TimeSpan.FromSeconds(5);

    private readonly IRabbitMqConnectionProvider _connectionProvider;
    private readonly RabbitMqOptions _options;
    private readonly ILogger<RabbitMqConsumer> _logger;
    private readonly SemaphoreSlim _subscriptionLock = new(1, 1);
    private readonly object _terminalSync = new();

    private RabbitMqConsumerTerminalShutdownException? _terminalShutdownFailure;
    private IChannel? _quarantinedChannel;
    private CancellationTokenSource? _quarantinedProcessingCancellation;
    private CancellationTokenSource? _quarantinedSubscriptionCancellation;
    private Task[]? _quarantinedOperations;

    public RabbitMqConsumer(
        IRabbitMqConnectionProvider connectionProvider,
        IOptions<RabbitMqOptions> options,
        ILogger<RabbitMqConsumer> logger)
    {
        _connectionProvider = connectionProvider;
        _options = options.Value;
        _logger = logger;
    }

    /// <summary>
    /// Runs a manual-ack subscription until shutdown, delivery failure, or unexpected broker event.
    /// </summary>
    /// <remarks>
    /// The delivery handler must copy or deserialize the message payload before returning and
    /// must not retain or dispose the borrowed channel or delivery event arguments. Shutdown
    /// stops admission, cancels the subscription, and waits up to the configured drain period
    /// before requesting processing cancellation and allowing a further bounded period.
    /// Unfinished deliveries remain unacknowledged. Each timeout bounds only this method's wait;
    /// it does not stop the underlying operation. Such operations are observed, and their
    /// cancellation resources and subscription gate remain held until they finish. A terminal
    /// shutdown failure is reported as RabbitMqConsumerTerminalShutdownException and prevents
    /// later subscriptions on this instance. If channel disposal fails, the channel and related
    /// resources are retained permanently. Unexpected channel shutdowns retain the broker reply
    /// code and text in RabbitMqChannelShutdownException. A handler that ignores cancellation
    /// cannot be forcibly stopped.
    /// </remarks>
    public async Task RunAsync(
        RabbitMqDeliveryHandler deliveryHandler,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(deliveryHandler);
        ThrowIfTerminalShutdown();

        await _subscriptionLock.WaitAsync(cancellationToken);

        try
        {
            ThrowIfTerminalShutdown();
        }
        catch
        {
            _subscriptionLock.Release();
            throw;
        }

        var processingCancellation = new CancellationTokenSource();
        var stateSync = new object();
        var subscriptionFailure = new TaskCompletionSource<Exception>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var activeHandlersDrained = CreateCompletedSignal();
        var acceptingDeliveries = true;
        var cleanupStarted = false;
        var applicationCancellationRequested = false;
        var brokerCancellationObserved = false;
        var unexpectedChannelShutdownObserved = false;
        var activeHandlerCount = 0;
        var resourcesTransferred = false;
        var releaseSubscriptionLock = true;
        var runFailure = (ExceptionDispatchInfo?)null;
        Exception? cleanupFailure = null;
        IChannel? channel = null;
        AsyncEventingBasicConsumer? consumer = null;
        AsyncEventHandler<ShutdownEventArgs>? channelShutdownHandler = null;
        AsyncEventHandler<ConsumerEventArgs>? consumerUnregisteredHandler = null;
        string? consumerTag = null;
        CancellationTokenSource? subscriptionCleanupCancellation = null;
        Task<Exception?>? subscriptionCancellationObserver = null;
        Task<Exception?>? processingCancellationObserver = null;
        Task<Exception?>? channelDisposalObserver = null;
        var channelDisposalFailed = false;

        void StopAdmission()
        {
            lock (stateSync)
            {
                acceptingDeliveries = false;
            }
        }

        bool TryAdmitDelivery()
        {
            lock (stateSync)
            {
                if (!acceptingDeliveries)
                {
                    return false;
                }

                if (activeHandlerCount == 0)
                {
                    activeHandlersDrained = CreateCompletionSignal();
                }

                activeHandlerCount++;
                return true;
            }
        }

        void CompleteDelivery()
        {
            lock (stateSync)
            {
                activeHandlerCount--;

                if (activeHandlerCount == 0)
                {
                    activeHandlersDrained.TrySetResult(true);
                }
            }
        }

        Task StopAdmissionAndGetDrainTask()
        {
            lock (stateSync)
            {
                cleanupStarted = true;
                acceptingDeliveries = false;
                return activeHandlersDrained.Task;
            }
        }

        void SignalHandlerFailure(Exception exception)
        {
            lock (stateSync)
            {
                acceptingDeliveries = false;
                subscriptionFailure.TrySetResult(
                    new RabbitMqDeliveryHandlerException(exception));
            }
        }

        void SignalChannelShutdown(ShutdownEventArgs shutdown)
        {
            lock (stateSync)
            {
                if (cleanupStarted)
                {
                    return;
                }

                acceptingDeliveries = false;
                unexpectedChannelShutdownObserved = true;
                subscriptionFailure.TrySetResult(
                    new RabbitMqChannelShutdownException(shutdown));
            }
        }

        void SignalBrokerCancellation(ConsumerEventArgs cancellation)
        {
            lock (stateSync)
            {
                if (cleanupStarted || applicationCancellationRequested)
                {
                    return;
                }

                acceptingDeliveries = false;
                brokerCancellationObserved = true;
                subscriptionFailure.TrySetResult(
                    new RabbitMqConsumerCancelledException(
                        cancellation.ConsumerTags));
            }
        }

        using var lifecycleRegistration = cancellationToken.Register(StopAdmission);

        try
        {
            try
            {
                var connection = await _connectionProvider.GetConnectionAsync(
                    cancellationToken);
                channel = await connection.CreateChannelAsync(
                    cancellationToken: cancellationToken);

                await channel.BasicQosAsync(
                    prefetchSize: 0,
                    prefetchCount: _options.PrefetchCount,
                    global: false,
                    cancellationToken: cancellationToken);

                consumer = new AsyncEventingBasicConsumer(channel);
                channelShutdownHandler = (_, shutdown) =>
                {
                    SignalChannelShutdown(shutdown);
                    return Task.CompletedTask;
                };
                consumerUnregisteredHandler = (_, cancellation) =>
                {
                    SignalBrokerCancellation(cancellation);
                    return Task.CompletedTask;
                };

                channel.ChannelShutdownAsync += channelShutdownHandler;
                consumer.UnregisteredAsync += consumerUnregisteredHandler;
                consumer.ReceivedAsync += async (_, delivery) =>
                {
                    if (!TryAdmitDelivery())
                    {
                        return;
                    }

                    try
                    {
                        processingCancellation.Token.ThrowIfCancellationRequested();
                        await deliveryHandler(
                            channel,
                            delivery,
                            processingCancellation.Token);
                    }
                    catch (OperationCanceledException)
                        when (processingCancellation.IsCancellationRequested)
                    {
                    }
                    catch (Exception exception)
                    {
                        SignalHandlerFailure(exception);
                    }
                    finally
                    {
                        CompleteDelivery();
                    }
                };

                consumerTag = await channel.BasicConsumeAsync(
                    queue: _options.QueueName,
                    autoAck: false,
                    consumer: consumer,
                    cancellationToken: cancellationToken);

                _logger.LogInformation(
                    "RabbitMQ consumer subscribed to queue {QueueName}.",
                    _options.QueueName);

                var processingFailure = await subscriptionFailure.Task.WaitAsync(
                    cancellationToken);
                ExceptionDispatchInfo.Capture(processingFailure).Throw();
            }
            catch (Exception exception)
            {
                runFailure = ExceptionDispatchInfo.Capture(exception);
            }

            var drainTask = StopAdmissionAndGetDrainTask();
            bool cancelSubscription;

            lock (stateSync)
            {
                cancelSubscription =
                    !brokerCancellationObserved &&
                    !unexpectedChannelShutdownObserved;
                applicationCancellationRequested = cancelSubscription;
            }

            if (channel is not null &&
                consumerTag is not null &&
                cancelSubscription)
            {
                subscriptionCleanupCancellation = new CancellationTokenSource(
                    SubscriptionCleanupTimeout);

                try
                {
                    var cancellationTask = channel.BasicCancelAsync(
                        consumerTag,
                        cancellationToken: subscriptionCleanupCancellation.Token);
                    subscriptionCancellationObserver = ObserveOperationAsync(
                        cancellationTask,
                        "subscription cancellation");

                    try
                    {
                        cleanupFailure = await subscriptionCancellationObserver
                            .WaitAsync(
                                SubscriptionCleanupTimeout,
                                CancellationToken.None);
                    }
                    catch (TimeoutException)
                    {
                        _logger.LogWarning(
                            "RabbitMQ subscription cancellation exceeded its bounded wait.");
                    }
                }
                catch (Exception exception)
                {
                    cleanupFailure ??= exception;
                    _logger.LogWarning(
                        exception,
                        "Failed to start RabbitMQ subscription cancellation.");

                    subscriptionCleanupCancellation.Dispose();
                    subscriptionCleanupCancellation = null;
                }
            }

            var drained = await WaitForDrainAsync(
                drainTask,
                _options.ProcessingDrainTimeout);

            if (!drained)
            {
                try
                {
                    var cancellationTask = processingCancellation.CancelAsync();
                    processingCancellationObserver = ObserveOperationAsync(
                        cancellationTask,
                        "processing cancellation");

                    var cancellationAndDrain = Task.WhenAll(
                        drainTask,
                        processingCancellationObserver);

                    try
                    {
                        await cancellationAndDrain.WaitAsync(
                            ProcessingCancellationTimeout,
                            CancellationToken.None);
                    }
                    catch (TimeoutException)
                    {
                        _logger.LogWarning(
                            "Active message processing did not finish during its bounded cancellation period.");
                    }
                    catch (Exception exception)
                    {
                        cleanupFailure ??= exception;
                    }
                }
                catch (Exception exception)
                {
                    cleanupFailure ??= exception;
                    _logger.LogWarning(
                        exception,
                        "Failed to start asynchronous processing cancellation.");

                    try
                    {
                        await drainTask.WaitAsync(
                            ProcessingCancellationTimeout,
                            CancellationToken.None);
                    }
                    catch (TimeoutException)
                    {
                        _logger.LogWarning(
                            "Active message processing remained in flight after cancellation could not be started.");
                    }
                }
            }

            if (channel is not null)
            {
                try
                {
                    channelDisposalObserver = ObserveOperationAsync(
                        channel.DisposeAsync().AsTask(),
                        "consumer channel disposal");

                    try
                    {
                        var disposalFailure = await channelDisposalObserver.WaitAsync(
                            ChannelDisposalTimeout,
                            CancellationToken.None);
                        if (disposalFailure is not null)
                        {
                            channelDisposalFailed = true;
                            cleanupFailure ??= disposalFailure;
                        }
                    }
                    catch (TimeoutException)
                    {
                        _logger.LogError(
                            "RabbitMQ consumer channel disposal exceeded its bounded wait.");
                    }
                }
                catch (Exception exception)
                {
                    channelDisposalFailed = true;
                    cleanupFailure ??= exception;
                    _logger.LogError(
                        exception,
                        "Failed to start RabbitMQ consumer channel disposal.");
                }
            }

            try
            {
                if (channel is not null && channelShutdownHandler is not null)
                {
                    channel.ChannelShutdownAsync -= channelShutdownHandler;
                }

                if (consumer is not null &&
                    consumerUnregisteredHandler is not null)
                {
                    consumer.UnregisteredAsync -= consumerUnregisteredHandler;
                }
            }
            catch (Exception exception)
            {
                cleanupFailure ??= exception;
                _logger.LogWarning(
                    exception,
                    "Failed to detach RabbitMQ lifecycle event handlers.");
            }

            if (subscriptionFailure.Task.IsCompletedSuccessfully)
            {
                runFailure = ExceptionDispatchInfo.Capture(
                    subscriptionFailure.Task.Result);
            }

            var pendingOperations = new List<(Task Task, string Name)>();
            AddPendingOperation(drainTask, "active message handlers", pendingOperations);
            AddPendingOperation(
                subscriptionCancellationObserver,
                "subscription cancellation",
                pendingOperations);
            AddPendingOperation(
                processingCancellationObserver,
                "processing cancellation callbacks",
                pendingOperations);
            AddPendingOperation(
                channelDisposalObserver,
                "consumer channel disposal",
                pendingOperations);

            if (channelDisposalObserver is { IsCompletedSuccessfully: true } &&
                channelDisposalObserver.Result is not null)
            {
                channelDisposalFailed = true;
                cleanupFailure ??= channelDisposalObserver.Result;
            }

            if (channelDisposalObserver is not null &&
                (channelDisposalObserver.IsFaulted ||
                 channelDisposalObserver.IsCanceled))
            {
                channelDisposalFailed = true;
            }

            var terminalShutdown = channelDisposalFailed ||
                                   pendingOperations.Count > 0;

            if (terminalShutdown)
            {
                var terminalCause = runFailure?.SourceException ??
                    cleanupFailure ??
                    new TimeoutException(
                        "RabbitMQ consumer shutdown did not complete within its bounded waits.");
                var terminalException =
                    new RabbitMqConsumerTerminalShutdownException(
                        "Safe RabbitMQ consumer shutdown could not be established; this consumer will not subscribe again.",
                        terminalCause);

                MarkTerminalShutdown(terminalException);
                runFailure = ExceptionDispatchInfo.Capture(terminalException);

                resourcesTransferred = true;
                releaseSubscriptionLock = false;

                var pendingTasks = pendingOperations
                    .Select(operation => operation.Task)
                    .ToArray();

                if (pendingTasks.Length == 0 && channelDisposalFailed)
                {
                    RetainTerminalResources(
                        channel,
                        processingCancellation,
                        subscriptionCleanupCancellation,
                        pendingTasks);
                }
                else
                {
                    _ = CompleteDeferredCleanupAsync(
                        pendingOperations.ToArray(),
                        channelDisposalObserver,
                        channel,
                        processingCancellation,
                        subscriptionCleanupCancellation);
                }
            }

            runFailure?.Throw();
        }
        finally
        {
            if (!resourcesTransferred)
            {
                processingCancellation.Dispose();
                subscriptionCleanupCancellation?.Dispose();
            }

            if (releaseSubscriptionLock)
            {
                _subscriptionLock.Release();
            }
        }
    }

    private async Task<Exception?> ObserveOperationAsync(
        Task operation,
        string operationName)
    {
        try
        {
            await operation;
            return null;
        }
        catch (Exception exception)
        {
            _logger.LogWarning(
                exception,
                "RabbitMQ consumer cleanup operation {CleanupOperation} failed.",
                operationName);
            return exception;
        }
    }

    private async Task CompleteDeferredCleanupAsync(
        (Task Task, string Name)[] pendingOperations,
        Task<Exception?>? channelDisposalObserver,
        IChannel? channel,
        CancellationTokenSource processingCancellation,
        CancellationTokenSource? subscriptionCleanupCancellation)
    {
        var observers = pendingOperations
            .Select(operation => ObserveOperationAsync(
                operation.Task,
                operation.Name))
            .ToArray();

        await Task.WhenAll(observers);

        var channelDisposalFailed =
            channelDisposalObserver is { IsCompletedSuccessfully: true } &&
            channelDisposalObserver.Result is not null ||
            channelDisposalObserver is not null &&
            (channelDisposalObserver.IsFaulted ||
             channelDisposalObserver.IsCanceled);

        if (channelDisposalFailed)
        {
            RetainTerminalResources(
                channel,
                processingCancellation,
                subscriptionCleanupCancellation,
                pendingOperations.Select(operation => operation.Task).ToArray());
            return;
        }

        processingCancellation.Dispose();
        subscriptionCleanupCancellation?.Dispose();
        _subscriptionLock.Release();
    }

    private void MarkTerminalShutdown(
        RabbitMqConsumerTerminalShutdownException exception)
    {
        lock (_terminalSync)
        {
            _terminalShutdownFailure ??= exception;
        }
    }

    private void RetainTerminalResources(
        IChannel? channel,
        CancellationTokenSource processingCancellation,
        CancellationTokenSource? subscriptionCleanupCancellation,
        Task[] operations)
    {
        lock (_terminalSync)
        {
            _quarantinedChannel = channel;
            _quarantinedProcessingCancellation = processingCancellation;
            _quarantinedSubscriptionCancellation = subscriptionCleanupCancellation;
            _quarantinedOperations = operations;
        }
    }

    private void ThrowIfTerminalShutdown()
    {
        RabbitMqConsumerTerminalShutdownException? terminalFailure;

        lock (_terminalSync)
        {
            terminalFailure = _terminalShutdownFailure;
        }

        if (terminalFailure is not null)
        {
            ExceptionDispatchInfo.Capture(terminalFailure).Throw();
        }
    }

    private static void AddPendingOperation(
        Task? task,
        string name,
        ICollection<(Task Task, string Name)> pendingOperations)
    {
        if (task is not null && !task.IsCompleted)
        {
            pendingOperations.Add((task, name));
        }
    }

    private static async Task<bool> WaitForDrainAsync(
        Task drainTask,
        TimeSpan timeout)
    {
        try
        {
            await drainTask.WaitAsync(timeout);
            return true;
        }
        catch (TimeoutException)
        {
            return false;
        }
    }

    private static TaskCompletionSource<bool> CreateCompletedSignal()
    {
        var completion = CreateCompletionSignal();
        completion.SetResult(true);
        return completion;
    }

    private static TaskCompletionSource<bool> CreateCompletionSignal()
    {
        return new TaskCompletionSource<bool>(
            TaskCreationOptions.RunContinuationsAsynchronously);
    }
}
