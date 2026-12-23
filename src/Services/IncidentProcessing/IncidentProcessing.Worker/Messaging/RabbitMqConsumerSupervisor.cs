using System.Net.Sockets;
using IncidentProcessing.Worker.Configuration;
using Microsoft.Extensions.Options;
using RabbitMQ.Client;
using RabbitMQ.Client.Exceptions;

namespace IncidentProcessing.Worker.Messaging;

public sealed class RabbitMqConsumerSupervisor
{
    private readonly Func<RabbitMqDeliveryHandler, CancellationToken, Task>
        _subscriptionAttempt;
    private readonly Func<TimeSpan, CancellationToken, Task> _recoveryDelay;
    private readonly TimeSpan _initialDelay;
    private readonly TimeSpan _maxDelay;
    private readonly ILogger<RabbitMqConsumerSupervisor> _logger;

    public RabbitMqConsumerSupervisor(
        RabbitMqConsumer consumer,
        IOptions<RabbitMqSupervisorOptions> options,
        ILogger<RabbitMqConsumerSupervisor> logger)
        : this(
            consumer.RunAsync,
            DelayAsync,
            options.Value,
            logger)
    {
    }

    public RabbitMqConsumerSupervisor(
        Func<RabbitMqDeliveryHandler, CancellationToken, Task> subscriptionAttempt,
        Func<TimeSpan, CancellationToken, Task> recoveryDelay,
        RabbitMqSupervisorOptions options,
        ILogger<RabbitMqConsumerSupervisor> logger)
    {
        ArgumentNullException.ThrowIfNull(subscriptionAttempt);
        ArgumentNullException.ThrowIfNull(recoveryDelay);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(logger);
        options.Validate();

        _subscriptionAttempt = subscriptionAttempt;
        _recoveryDelay = recoveryDelay;
        _initialDelay = options.InitialDelay;
        _maxDelay = options.MaxDelay;
        _logger = logger;
    }

    /// <summary>
    /// Runs subscriptions sequentially and backs off only for recognized transient RabbitMQ
    /// transport and shutdown failures.
    /// </summary>
    /// <remarks>
    /// Backoff grows across recoverable failures and remains capped; it is not reset when a
    /// subscription attempt starts. This supervisor has no stable-session signal, so stable-session
    /// reset and jitter are deferred to later resilience hardening.
    /// </remarks>
    public async Task RunAsync(
        RabbitMqDeliveryHandler deliveryHandler,
        CancellationToken shutdownToken)
    {
        ArgumentNullException.ThrowIfNull(deliveryHandler);
        var retryDelay = _initialDelay;

        while (!shutdownToken.IsCancellationRequested)
        {
            try
            {
                await _subscriptionAttempt(deliveryHandler, shutdownToken);

                if (shutdownToken.IsCancellationRequested)
                {
                    return;
                }

                throw new InvalidOperationException(
                    "The RabbitMQ subscription returned without shutdown being requested.");
            }
            catch (OperationCanceledException)
                when (shutdownToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception exception) when (IsRecoverableFailure(exception))
            {
                if (shutdownToken.IsCancellationRequested)
                {
                    return;
                }

                _logger.LogWarning(
                    "Recoverable RabbitMQ subscription failure {FailureType}; retrying after {RetryDelay}.",
                    exception.GetType().Name,
                    retryDelay);

                try
                {
                    await _recoveryDelay(retryDelay, shutdownToken);
                }
                catch (OperationCanceledException)
                    when (shutdownToken.IsCancellationRequested)
                {
                    return;
                }

                retryDelay = IncreaseDelay(retryDelay, _maxDelay);
            }
        }
    }

    private static bool IsRecoverableFailure(Exception exception)
    {
        var exceptions = GetExceptionChain(exception);

        if (exceptions.Any(IsAuthenticationOrAuthorizationFailure) ||
            exceptions.Any(static candidate =>
            candidate is RabbitMqDeliveryHandlerException or
                RabbitMqConsumerCancelledException or
                    RabbitMqConsumerTerminalShutdownException or
                    RabbitMqConnectionLifecycleException))
        {
            return false;
        }

        return IsRecoverableFailureCore(exception);
    }

    private static bool IsRecoverableFailureCore(Exception exception)
    {
        return exception switch
        {
            AggregateException aggregate =>
                aggregate.InnerExceptions.Count > 0 &&
                aggregate.InnerExceptions.All(IsRecoverableFailureCore),
            RabbitMqChannelShutdownException shutdown =>
                IsRecoverableShutdown(shutdown.Initiator, shutdown.ReplyCode),
            OperationInterruptedException interrupted =>
                IsRecoverableShutdown(
                    interrupted.ShutdownReason?.Initiator,
                    interrupted.ShutdownReason?.ReplyCode),
            BrokerUnreachableException unreachable =>
                IsTransientConnectionCause(unreachable.InnerException),
            ConnectFailureException connectFailure =>
                IsTransientConnectionCause(connectFailure.InnerException),
            _ => false
        };
    }

    private static bool IsTransientConnectionCause(Exception? exception)
    {
        return exception switch
        {
            null => false,
            AggregateException aggregate =>
                aggregate.InnerExceptions.Count > 0 &&
                aggregate.InnerExceptions.All(IsTransientConnectionCause),
            ConnectFailureException connectFailure =>
                IsTransientConnectionCause(connectFailure.InnerException),
            BrokerUnreachableException unreachable =>
                IsTransientConnectionCause(unreachable.InnerException),
            OperationInterruptedException interrupted =>
                IsRecoverableShutdown(
                    interrupted.ShutdownReason?.Initiator,
                    interrupted.ShutdownReason?.ReplyCode),
            RabbitMqChannelShutdownException shutdown =>
                IsRecoverableShutdown(shutdown.Initiator, shutdown.ReplyCode),
            SocketException socketFailure =>
                IsTransientSocketFailure(socketFailure),
            TimeoutException => true,
            ProtocolException => false,
            _ => false
        };
    }

    private static bool IsAuthenticationOrAuthorizationFailure(
        Exception exception)
    {
        if (exception is AuthenticationFailureException or
            PossibleAuthenticationFailureException)
        {
            return true;
        }

        var replyCode = exception switch
        {
            RabbitMqChannelShutdownException channelShutdown =>
                channelShutdown.ReplyCode,
            OperationInterruptedException interrupted =>
                interrupted.ShutdownReason?.ReplyCode,
            ProtocolException protocolException =>
                protocolException.ReplyCode,
            _ => null
        };

        return replyCode == 403;
    }

    private static bool IsRecoverableShutdown(
        ShutdownInitiator? initiator,
        ushort? replyCode)
    {
        return initiator == ShutdownInitiator.Library && replyCode == 0 ||
               initiator == ShutdownInitiator.Peer && replyCode == 320;
    }

    private static bool IsTransientSocketFailure(SocketException exception)
    {
        return exception.SocketErrorCode is
            SocketError.ConnectionAborted or
            SocketError.ConnectionRefused or
            SocketError.ConnectionReset or
            SocketError.HostUnreachable or
            SocketError.Interrupted or
            SocketError.NetworkDown or
            SocketError.NetworkUnreachable or
            SocketError.NotConnected or
            SocketError.Shutdown or
            SocketError.TimedOut or
            SocketError.TryAgain;
    }

    private static List<Exception> GetExceptionChain(Exception root)
    {
        var result = new List<Exception>();
        var pending = new Stack<Exception>();
        var seen = new HashSet<Exception>(
            ReferenceEqualityComparer.Instance);
        pending.Push(root);

        while (pending.TryPop(out var current))
        {
            if (!seen.Add(current))
            {
                continue;
            }

            result.Add(current);

            if (current is AggregateException aggregate)
            {
                foreach (var inner in aggregate.InnerExceptions)
                {
                    pending.Push(inner);
                }
            }
            else if (current.InnerException is not null)
            {
                pending.Push(current.InnerException);
            }
        }

        return result;
    }

    private static TimeSpan IncreaseDelay(TimeSpan current, TimeSpan maximum)
    {
        if (current >= maximum || current.Ticks > maximum.Ticks / 2)
        {
            return maximum;
        }

        return TimeSpan.FromTicks(current.Ticks * 2);
    }

    private static Task DelayAsync(
        TimeSpan delay,
        CancellationToken cancellationToken)
    {
        return Task.Delay(delay, cancellationToken);
    }
}
