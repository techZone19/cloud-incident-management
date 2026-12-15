using System;
using RabbitMQ.Client;

namespace EventIngestion.Api.Messaging;

public sealed class RabbitMqChannelProvider
: IRabbitMqChannelProvider, IAsyncDisposable
{
    private readonly IRabbitMqConnectionProvider _connectionProvider;
    private readonly ILogger<RabbitMqChannelProvider> _logger;
    private readonly SemaphoreSlim _channelLock = new(1, 1);
    private IChannel? _channel;

    public RabbitMqChannelProvider(
        IRabbitMqConnectionProvider connectionProvider,
        ILogger<RabbitMqChannelProvider> logger)
    {
        _connectionProvider = connectionProvider;
        _logger = logger;
    }

    public async Task ExecuteAsync(
    Func<IChannel, CancellationToken, Task> operation,
    CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(operation);

        await _channelLock.WaitAsync(cancellationToken);

        try
        {
            if (_channel is null)
            {
                var connection =
                    await _connectionProvider.GetConnectionAsync(
                        cancellationToken);

                var channelOptions = new CreateChannelOptions(
                    publisherConfirmationsEnabled: true,
                    publisherConfirmationTrackingEnabled: true);

                _channel = await connection.CreateChannelAsync(
                    channelOptions, cancellationToken);

                _logger.LogInformation(
                    "RabbitMQ channel created successfully.");
            }

            if (!_channel.IsOpen)
            {
                throw new InvalidOperationException(
                    "RabbitMQ publishing channel is unavailable");
            }

            await operation(_channel, cancellationToken);
        }
        finally
        {
            _channelLock.Release();
        }
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            if (_channel is not null)
            {
                await _channel.DisposeAsync();

                _logger.LogInformation(
                    "RabbitMQ publishing channel disposed");
            }
        }
        finally
        {
            _channelLock.Dispose();
        }
    }
}
