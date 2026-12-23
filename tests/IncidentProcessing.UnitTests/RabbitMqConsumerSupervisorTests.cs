using System.Net.Sockets;
using IncidentProcessing.Worker.Configuration;
using IncidentProcessing.Worker.Messaging;
using Microsoft.Extensions.Logging.Abstractions;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;
using RabbitMQ.Client.Exceptions;

namespace IncidentProcessing.UnitTests;

public class RabbitMqConsumerSupervisorTests
{
    [Fact]
    public async Task RunAsync_WhenConnectionTemporarilyFails_RetriesAndRecovers()
    {
        using var shutdown = new CancellationTokenSource();
        var attempts = 0;
        var delays = new List<TimeSpan>();
        var recovered = new TaskCompletionSource(
            TaskCreationOptions.RunContinuationsAsynchronously);

        var supervisor = CreateSupervisor(
            async (_, cancellationToken) =>
            {
                if (Interlocked.Increment(ref attempts) == 1)
                {
                    throw CreateConnectionFailure();
                }

                recovered.TrySetResult();
                await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            },
            (delay, _) =>
            {
                delays.Add(delay);
                return Task.CompletedTask;
            });

        var run = supervisor.RunAsync(NoopHandler, shutdown.Token);
        await recovered.Task.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal([TimeSpan.FromSeconds(1)], delays);
        shutdown.Cancel();
        await run;
        Assert.Equal(2, attempts);
    }

    [Fact]
    public async Task RunAsync_WhenConnectFailureHasTransientSocketCause_Retries()
    {
        using var shutdown = new CancellationTokenSource();
        var attempts = 0;
        var retryStarted = new TaskCompletionSource(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var supervisor = CreateSupervisor(
            async (_, cancellationToken) =>
            {
                if (Interlocked.Increment(ref attempts) == 1)
                {
                    throw CreateConnectFailure(
                        new SocketException(
                            (int)SocketError.ConnectionRefused));
                }

                retryStarted.TrySetResult();
                await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            });

        var run = supervisor.RunAsync(NoopHandler, shutdown.Token);
        await retryStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        shutdown.Cancel();
        await run;

        Assert.Equal(2, attempts);
    }

    [Fact]
    public async Task RunAsync_WhenConnectFailureHasUnknownCause_DoesNotRetry()
    {
        var failure = CreateConnectFailure(
            new InvalidOperationException("Unknown connection failure."));
        var attempts = 0;
        var supervisor = CreateSupervisor(
            (_, _) =>
            {
                attempts++;
                return Task.FromException(failure);
            });

        var actual = await Assert.ThrowsAsync<ConnectFailureException>(
            () => supervisor.RunAsync(NoopHandler, CancellationToken.None));

        Assert.Same(failure, actual);
        Assert.Equal(1, attempts);
    }

    [Fact]
    public async Task RunAsync_WhenConnectionAttemptTimesOut_Retries()
    {
        using var shutdown = new CancellationTokenSource();
        var attempts = 0;
        var retryStarted = new TaskCompletionSource(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var supervisor = CreateSupervisor(
            async (_, cancellationToken) =>
            {
                if (Interlocked.Increment(ref attempts) == 1)
                {
                    throw new BrokerUnreachableException(
                        new TimeoutException("Connection attempt timed out."));
                }

                retryStarted.TrySetResult();
                await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            });

        var run = supervisor.RunAsync(NoopHandler, shutdown.Token);
        await retryStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        shutdown.Cancel();
        await run;

        Assert.Equal(2, attempts);
    }

    [Fact]
    public async Task RunAsync_WhenApplicationTimeoutIsNotConnectionScoped_DoesNotRetry()
    {
        var failure = new TimeoutException("Application operation timed out.");
        var attempts = 0;
        var supervisor = CreateSupervisor(
            (_, _) =>
            {
                attempts++;
                return Task.FromException(failure);
            });

        var actual = await Assert.ThrowsAsync<TimeoutException>(
            () => supervisor.RunAsync(NoopHandler, CancellationToken.None));

        Assert.Same(failure, actual);
        Assert.Equal(1, attempts);
    }

    [Fact]
    public async Task RunAsync_WhenChannelShutdownIsRecoverable_RetriesSequentially()
    {
        using var shutdown = new CancellationTokenSource();
        var attempts = 0;
        var delayCount = 0;
        var recovered = new TaskCompletionSource(
            TaskCreationOptions.RunContinuationsAsynchronously);

        var supervisor = CreateSupervisor(
            async (_, cancellationToken) =>
            {
                if (Interlocked.Increment(ref attempts) == 1)
                {
                    throw new RabbitMqChannelShutdownException(
                        CreateShutdown(
                            ShutdownInitiator.Peer,
                            320,
                            "CONNECTION_FORCED"));
                }

                recovered.TrySetResult();
                await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            },
            (_, _) =>
            {
                Interlocked.Increment(ref delayCount);
                return Task.CompletedTask;
            });

        var run = supervisor.RunAsync(NoopHandler, shutdown.Token);
        await recovered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        shutdown.Cancel();
        await run;

        Assert.Equal(2, attempts);
        Assert.Equal(1, delayCount);
    }

    [Fact]
    public async Task RunAsync_WhenCancelledDuringRecoveryDelay_ExitsGracefully()
    {
        using var shutdown = new CancellationTokenSource();
        var delayStarted = new TaskCompletionSource<TimeSpan>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var attempts = 0;
        var supervisor = CreateSupervisor(
            (_, _) =>
            {
                attempts++;
                throw CreateConnectionFailure();
            },
            async (delay, cancellationToken) =>
            {
                delayStarted.TrySetResult(delay);
                await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            });

        var run = supervisor.RunAsync(NoopHandler, shutdown.Token);
        Assert.Equal(
            TimeSpan.FromSeconds(1),
            await delayStarted.Task.WaitAsync(TimeSpan.FromSeconds(5)));

        shutdown.Cancel();
        await run;
        Assert.Equal(1, attempts);
    }

    [Fact]
    public async Task RunAsync_WhenFailuresContinue_CapsExponentialBackoff()
    {
        using var shutdown = new CancellationTokenSource();
        var delays = new List<TimeSpan>();
        var attempts = 0;
        var supervisor = CreateSupervisor(
            (_, _) =>
            {
                attempts++;
                throw CreateConnectionFailure();
            },
            (delay, _) =>
            {
                delays.Add(delay);
                if (delays.Count == 7)
                {
                    shutdown.Cancel();
                }

                return Task.CompletedTask;
            });

        await supervisor.RunAsync(NoopHandler, shutdown.Token);

        Assert.Equal(
            [
                TimeSpan.FromSeconds(1),
                TimeSpan.FromSeconds(2),
                TimeSpan.FromSeconds(4),
                TimeSpan.FromSeconds(8),
                TimeSpan.FromSeconds(16),
                TimeSpan.FromSeconds(30),
                TimeSpan.FromSeconds(30)
            ],
            delays);
        Assert.Equal(7, attempts);
    }

    [Fact]
    public async Task RunAsync_WhenAuthenticationFails_DoesNotRetryEvenWithTransportFailure()
    {
        var authenticationFailure = new AuthenticationFailureException(
            "Authentication rejected.");
        var failure = new BrokerUnreachableException(
            new AggregateException(
                new SocketException((int)SocketError.ConnectionRefused),
                authenticationFailure));
        var attempts = 0;
        var supervisor = CreateSupervisor(
            (_, _) =>
            {
                attempts++;
                return Task.FromException(failure);
            });

        var actual = await Assert.ThrowsAsync<BrokerUnreachableException>(
            () => supervisor.RunAsync(NoopHandler, CancellationToken.None));

        Assert.Same(failure, actual);
        Assert.Equal(1, attempts);
    }

    [Fact]
    public async Task RunAsync_WhenAuthorizationIsDenied_DoesNotRetry()
    {
        var failure = new BrokerUnreachableException(
            new AggregateException(
                new OperationInterruptedException(
                    CreateShutdown(
                        ShutdownInitiator.Peer,
                        403,
                        "ACCESS_REFUSED")),
                new SocketException((int)SocketError.ConnectionRefused)));
        var attempts = 0;
        var supervisor = CreateSupervisor(
            (_, _) =>
            {
                attempts++;
                return Task.FromException(failure);
            });

        var actual = await Assert.ThrowsAsync<BrokerUnreachableException>(
            () => supervisor.RunAsync(NoopHandler, CancellationToken.None));

        Assert.Same(failure, actual);
        Assert.Equal(1, attempts);
    }

    [Fact]
    public async Task RunAsync_WhenAggregateContainsUnknownFailure_DoesNotRetryTransientInnerFailure()
    {
        var failure = new AggregateException(
            CreateConnectionFailure(),
            new InvalidOperationException("Unknown failure."));
        var attempts = 0;
        var supervisor = CreateSupervisor(
            (_, _) =>
            {
                attempts++;
                return Task.FromException(failure);
            });

        var actual = await Assert.ThrowsAsync<AggregateException>(
            () => supervisor.RunAsync(NoopHandler, CancellationToken.None));

        Assert.Same(failure, actual);
        Assert.Equal(1, attempts);
    }

    [Fact]
    public async Task RunAsync_WhenAggregateContainsPermanentBrokerFailure_DoesNotRetryTransientInnerFailure()
    {
        var failure = new AggregateException(
            CreateConnectionFailure(),
            new OperationInterruptedException(
                CreateShutdown(ShutdownInitiator.Peer, 404, "NOT_FOUND")));
        var attempts = 0;
        var supervisor = CreateSupervisor(
            (_, _) =>
            {
                attempts++;
                return Task.FromException(failure);
            });

        var actual = await Assert.ThrowsAsync<AggregateException>(
            () => supervisor.RunAsync(NoopHandler, CancellationToken.None));

        Assert.Same(failure, actual);
        Assert.Equal(1, attempts);
    }

    [Fact]
    public async Task RunAsync_WhenQueueIsMissing_DoesNotRetry()
    {
        var failure = new OperationInterruptedException(
            CreateShutdown(ShutdownInitiator.Peer, 404, "NOT_FOUND"));
        var attempts = 0;
        var supervisor = CreateSupervisor(
            (_, _) =>
            {
                attempts++;
                return Task.FromException(failure);
            });

        var actual = await Assert.ThrowsAsync<OperationInterruptedException>(
            () => supervisor.RunAsync(NoopHandler, CancellationToken.None));

        Assert.Same(failure, actual);
        Assert.Equal(1, attempts);
    }

    [Fact]
    public async Task RunAsync_WhenApplicationHandlerThrowsIOException_DoesNotRetry()
    {
        var failure = new IOException("Application handler failed.");
        var attempts = 0;
        var supervisor = CreateSupervisor(
            (_, _) =>
            {
                attempts++;
                return Task.FromException(failure);
            });

        var actual = await Assert.ThrowsAsync<IOException>(
            () => supervisor.RunAsync(NoopHandler, CancellationToken.None));

        Assert.Same(failure, actual);
        Assert.Equal(1, attempts);
    }

    [Fact]
    public async Task RunAsync_WhenApplicationHandlerThrowsRabbitMqTransportException_DoesNotRetry()
    {
        var handlerFailure = new RabbitMqDeliveryHandlerException(
            CreateConnectionFailure());
        var attempts = 0;
        var supervisor = CreateSupervisor(
            (_, _) =>
            {
                attempts++;
                return Task.FromException(handlerFailure);
            });

        var actual =
            await Assert.ThrowsAsync<RabbitMqDeliveryHandlerException>(
                () => supervisor.RunAsync(NoopHandler, CancellationToken.None));

        Assert.Same(handlerFailure, actual);
        Assert.Equal(1, attempts);
    }

    [Fact]
    public async Task RunAsync_WhenAcknowledgementOutcomeIsUncertain_DoesNotRetry()
    {
        var acknowledgementFailure =
            new RabbitMqDeliveryHandlerException(
                new OperationInterruptedException(
                    CreateShutdown(
                        ShutdownInitiator.Peer,
                        320,
                        "CONNECTION_FORCED")));
        var attempts = 0;
        var supervisor = CreateSupervisor(
            (_, _) =>
            {
                attempts++;
                return Task.FromException(acknowledgementFailure);
            });

        var actual =
            await Assert.ThrowsAsync<RabbitMqDeliveryHandlerException>(
                () => supervisor.RunAsync(NoopHandler, CancellationToken.None));

        Assert.Same(acknowledgementFailure, actual);
        Assert.Equal(1, attempts);
    }

    [Fact]
    public async Task RunAsync_WhenConsumerCleanupIsTerminal_DoesNotRetry()
    {
        var failure = new RabbitMqConsumerTerminalShutdownException(
            "Unsafe consumer cleanup.",
            new IOException("Original failure."));
        var attempts = 0;
        var supervisor = CreateSupervisor(
            (_, _) =>
            {
                attempts++;
                return Task.FromException(failure);
            });

        var actual =
            await Assert.ThrowsAsync<RabbitMqConsumerTerminalShutdownException>(
                () => supervisor.RunAsync(NoopHandler, CancellationToken.None));

        Assert.Same(failure, actual);
        Assert.Equal(1, attempts);
    }

    [Fact]
    public async Task RunAsync_WhenConnectionLifecycleIsTerminal_DoesNotRetry()
    {
        var failure = new RabbitMqConnectionLifecycleException(
            "Unsafe connection cleanup.");
        var attempts = 0;
        var supervisor = CreateSupervisor(
            (_, _) =>
            {
                attempts++;
                return Task.FromException(failure);
            });

        var actual =
            await Assert.ThrowsAsync<RabbitMqConnectionLifecycleException>(
                () => supervisor.RunAsync(NoopHandler, CancellationToken.None));

        Assert.Same(failure, actual);
        Assert.Equal(1, attempts);
    }

    [Fact]
    public async Task RunAsync_WhenAttemptFails_DoesNotOverlapSubscriptionAttempts()
    {
        using var shutdown = new CancellationTokenSource();
        var firstStarted = new TaskCompletionSource(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseFirst = new TaskCompletionSource(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var secondStarted = new TaskCompletionSource(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var activeAttempts = 0;
        var maximumActiveAttempts = 0;
        var attempts = 0;

        var supervisor = CreateSupervisor(
            async (_, cancellationToken) =>
            {
                var active = Interlocked.Increment(ref activeAttempts);
                UpdateMaximum(ref maximumActiveAttempts, active);

                try
                {
                    if (Interlocked.Increment(ref attempts) == 1)
                    {
                        firstStarted.TrySetResult();
                        await releaseFirst.Task;
                        throw CreateConnectionFailure();
                    }

                    secondStarted.TrySetResult();
                    await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
                }
                finally
                {
                    Interlocked.Decrement(ref activeAttempts);
                }
            },
            (_, _) => Task.CompletedTask);

        var run = supervisor.RunAsync(NoopHandler, shutdown.Token);
        await firstStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.False(secondStarted.Task.IsCompleted);

        releaseFirst.TrySetResult();
        await secondStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        shutdown.Cancel();
        await run;

        Assert.Equal(1, maximumActiveAttempts);
        Assert.Equal(2, attempts);
    }

    [Fact]
    public async Task RunAsync_WhenSubscriptionReturnsUnexpectedly_FailsWithoutRetrying()
    {
        var attempts = 0;
        var supervisor = CreateSupervisor(
            (_, _) =>
            {
                attempts++;
                return Task.CompletedTask;
            });

        var failure = await Assert.ThrowsAsync<InvalidOperationException>(
            () => supervisor.RunAsync(NoopHandler, CancellationToken.None));

        Assert.Contains("returned without shutdown", failure.Message);
        Assert.Equal(1, attempts);
    }

    private static RabbitMqConsumerSupervisor CreateSupervisor(
        Func<RabbitMqDeliveryHandler, CancellationToken, Task> subscriptionAttempt,
        Func<TimeSpan, CancellationToken, Task>? recoveryDelay = null)
    {
        return new RabbitMqConsumerSupervisor(
            subscriptionAttempt,
            recoveryDelay ?? ((_, _) => Task.CompletedTask),
            new RabbitMqSupervisorOptions(),
            NullLogger<RabbitMqConsumerSupervisor>.Instance);
    }

    private static BrokerUnreachableException CreateConnectionFailure()
    {
        return new BrokerUnreachableException(
            new AggregateException(
                new SocketException((int)SocketError.ConnectionRefused)));
    }

    private static ConnectFailureException CreateConnectFailure(
        Exception innerException)
    {
        return new ConnectFailureException(
            "RabbitMQ connection failed.",
            innerException);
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
            new InvalidOperationException("RabbitMQ shutdown."),
            CancellationToken.None);
    }

    private static Task NoopHandler(
        IChannel _,
        BasicDeliverEventArgs __,
        CancellationToken ___)
    {
        return Task.CompletedTask;
    }

    private static void UpdateMaximum(ref int maximum, int value)
    {
        var current = Volatile.Read(ref maximum);
        while (value > current)
        {
            var observed = Interlocked.CompareExchange(
                ref maximum,
                value,
                current);
            if (observed == current)
            {
                return;
            }

            current = observed;
        }
    }
}
