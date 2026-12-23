using RabbitMQ.Client;

namespace IncidentProcessing.Worker.Messaging;

public sealed class RabbitMqConnectionProvider : IRabbitMqConnectionProvider, IAsyncDisposable
{
    private static readonly TimeSpan ConnectionCleanupTimeout =
        TimeSpan.FromSeconds(5);

    private readonly IConnectionFactory _connectionFactory;
    private readonly ILogger<RabbitMqConnectionProvider> _logger;
    private readonly SemaphoreSlim _connectionLock = new(1, 1);
    private readonly object _lifecycleLock = new();
    private readonly CancellationTokenSource _disposeCancellation = new();

    private IConnection? _connection;
    private Task<Exception?>? _connectionCleanupTask;
    private TaskCompletionSource<bool>? _activeOperationsDrained;
    private Task? _disposeTask;
    private Exception? _terminalConnectionFailure;
    private int _activeOperations;
    private bool _disposeRequested;

    public RabbitMqConnectionProvider(
        IConnectionFactory connectionFactory,
        ILogger<RabbitMqConnectionProvider> logger)
    {
        _connectionFactory = connectionFactory;
        _logger = logger;
    }

    /// <summary>
    /// Returns the shared RabbitMQ connection, creating it on the first request.
    /// </summary>
    /// <remarks>
    /// Closed connections are disposed before a replacement is created. Cleanup failures or
    /// cleanup timeouts make this provider terminal; a later Worker supervision lifecycle must
    /// create a new provider rather than retrying connection replacement here.
    /// </remarks>
    public async Task<IConnection> GetConnectionAsync(
        CancellationToken cancellationToken = default)
    {
        BeginOperation();

        var semaphoreAcquired = false;

        try
        {
            using var linkedCancellation = CancellationTokenSource.CreateLinkedTokenSource(
                cancellationToken,
                _disposeCancellation.Token);

            await _connectionLock.WaitAsync(linkedCancellation.Token);
            semaphoreAcquired = true;
            ThrowIfDisposalRequested();
            ThrowIfTerminalConnectionFailure();

            if (_connection is null)
            {
                await CreateConnectionAsync(linkedCancellation.Token);
                ThrowIfDisposalRequested();
            }
            else if (!_connection.IsOpen)
            {
                await ReplaceClosedConnectionAsync(linkedCancellation.Token);
                ThrowIfDisposalRequested();
            }

            var connection = _connection
                ?? throw new InvalidOperationException(
                    "RabbitMQ connection initialization did not produce a connection.");

            if (!connection.IsOpen)
            {
                throw new InvalidOperationException(
                    "The replacement RabbitMQ connection is unavailable because it is not open.");
            }

            return connection;
        }
        finally
        {
            if (semaphoreAcquired)
            {
                _connectionLock.Release();
            }

            EndOperation();
        }
    }

    public ValueTask DisposeAsync()
    {
        TaskCompletionSource<bool> disposalCompletion;
        Task activeOperationsDrained;

        lock (_lifecycleLock)
        {
            if (_disposeTask is not null)
            {
                return new ValueTask(_disposeTask);
            }

            _disposeRequested = true;

            if (_activeOperations == 0)
            {
                activeOperationsDrained = Task.CompletedTask;
            }
            else
            {
                _activeOperationsDrained = CreateCompletionSource();
                activeOperationsDrained = _activeOperationsDrained.Task;
            }

            disposalCompletion = CreateCompletionSource();
            _disposeTask = disposalCompletion.Task;
        }

        Task cancellationCallbacks;
        try
        {
            cancellationCallbacks = _disposeCancellation.CancelAsync();
        }
        catch (Exception exception)
        {
            cancellationCallbacks = Task.FromException(exception);
        }

        _ = CompleteDisposalAsync(
            activeOperationsDrained,
            cancellationCallbacks,
            disposalCompletion);

        return new ValueTask(disposalCompletion.Task);
    }

    private async Task ReplaceClosedConnectionAsync(
        CancellationToken cancellationToken)
    {
        var existingConnection = _connection
            ?? throw new InvalidOperationException(
                "A closed RabbitMQ connection was expected for replacement.");

        if (_connectionCleanupTask is null)
        {
            try
            {
                var cleanup = existingConnection.DisposeAsync().AsTask();
                _connectionCleanupTask = ObserveConnectionCleanupAsync(cleanup);
            }
            catch (Exception exception)
            {
                _logger.LogError(
                    exception,
                    "Failed to start cleanup of a closed RabbitMQ worker connection.");
                _connectionCleanupTask = Task.FromResult<Exception?>(exception);
            }
        }

        Exception? cleanupFailure;

        try
        {
            cleanupFailure = await _connectionCleanupTask.WaitAsync(
                ConnectionCleanupTimeout,
                cancellationToken);
        }
        catch (TimeoutException exception)
        {
            throw MarkTerminalConnectionFailure(
                "Cleanup of the closed RabbitMQ connection exceeded its bounded wait.",
                exception);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }

        if (cleanupFailure is not null)
        {
            throw MarkTerminalConnectionFailure(
                "Cleanup of the closed RabbitMQ connection failed.",
                cleanupFailure);
        }

        _connection = null;
        _connectionCleanupTask = null;
        await CreateConnectionAsync(cancellationToken);
    }

    private async Task<Exception?> ObserveConnectionCleanupAsync(Task cleanup)
    {
        try
        {
            await cleanup;
            return null;
        }
        catch (Exception exception)
        {
            _logger.LogError(
                exception,
                "Cleanup of a closed RabbitMQ worker connection failed.");
            return exception;
        }
    }

    private async Task CreateConnectionAsync(CancellationToken cancellationToken)
    {
        _logger.LogInformation("Establishing RabbitMQ worker connection.");

        var connection = await _connectionFactory.CreateConnectionAsync(
            cancellationToken);

        _connection = connection;
        _logger.LogInformation("RabbitMQ worker connection created.");
    }

    private async Task CompleteDisposalAsync(
        Task activeOperationsDrained,
        Task cancellationCallbacks,
        TaskCompletionSource<bool> disposalCompletion)
    {
        var lockAcquired = false;
        var failures = new List<Exception>();

        try
        {
            await ObserveDisposalOperationAsync(
                cancellationCallbacks,
                "RabbitMQ connection-provider cancellation callbacks",
                failures);
            await activeOperationsDrained;
            await _connectionLock.WaitAsync(CancellationToken.None);
            lockAcquired = true;

            if (_connectionCleanupTask is not null)
            {
                try
                {
                    var cleanupFailure = await _connectionCleanupTask;
                    if (cleanupFailure is not null)
                    {
                        failures.Add(cleanupFailure);
                    }
                    else
                    {
                        _connection = null;
                    }
                }
                catch (Exception exception)
                {
                    failures.Add(exception);
                }
            }
            else if (_connection is not null)
            {
                try
                {
                    _logger.LogInformation("Disposing RabbitMQ worker connection.");
                    await _connection.DisposeAsync();
                    _connection = null;
                    _logger.LogInformation(
                        "RabbitMQ worker connection disposed successfully.");
                }
                catch (Exception exception)
                {
                    _logger.LogError(
                        exception,
                        "Failed to dispose the RabbitMQ worker connection.");
                    failures.Add(exception);
                }
            }
        }
        catch (Exception exception)
        {
            failures.Add(exception);
        }
        finally
        {
            if (lockAcquired)
            {
                _connectionLock.Release();
            }

            _connectionLock.Dispose();
            _disposeCancellation.Dispose();
        }

        if (failures.Count == 0)
        {
            disposalCompletion.TrySetResult(true);
        }
        else if (failures.Count == 1)
        {
            disposalCompletion.TrySetException(failures[0]);
        }
        else
        {
            disposalCompletion.TrySetException(
                new AggregateException(
                    "RabbitMQ connection-provider disposal encountered multiple failures.",
                    failures));
        }
    }

    private async Task ObserveDisposalOperationAsync(
        Task operation,
        string operationName,
        ICollection<Exception> failures)
    {
        try
        {
            await operation;
        }
        catch (Exception exception)
        {
            _logger.LogError(
                exception,
                "{RabbitMqOperation} failed during connection-provider disposal.",
                operationName);
            failures.Add(exception);
        }
    }

    private Exception MarkTerminalConnectionFailure(
        string message,
        Exception innerException)
    {
        _terminalConnectionFailure ??= new RabbitMqConnectionLifecycleException(
            message,
            innerException);

        return _terminalConnectionFailure;
    }

    private void BeginOperation()
    {
        lock (_lifecycleLock)
        {
            if (_disposeRequested)
            {
                throw new ObjectDisposedException(
                    nameof(RabbitMqConnectionProvider));
            }

            _activeOperations++;
        }
    }

    private void EndOperation()
    {
        TaskCompletionSource<bool>? operationsDrained = null;

        lock (_lifecycleLock)
        {
            _activeOperations--;

            if (_disposeRequested && _activeOperations == 0)
            {
                operationsDrained = _activeOperationsDrained;
            }
        }

        operationsDrained?.TrySetResult(true);
    }

    private void ThrowIfDisposalRequested()
    {
        lock (_lifecycleLock)
        {
            if (_disposeRequested)
            {
                throw new ObjectDisposedException(
                    nameof(RabbitMqConnectionProvider));
            }
        }
    }

    private void ThrowIfTerminalConnectionFailure()
    {
        if (_terminalConnectionFailure is not null)
        {
            throw _terminalConnectionFailure;
        }
    }

    private static TaskCompletionSource<bool> CreateCompletionSource()
    {
        return new TaskCompletionSource<bool>(
            TaskCreationOptions.RunContinuationsAsynchronously);
    }
}
