using System;
using Microsoft.Extensions.Options;
using EventIngestion.Api.Configuration;
using RabbitMQ.Client;

namespace EventIngestion.Api.Messaging;

public sealed class RabbitMqConnectionProvider : IRabbitMqConnectionProvider, IAsyncDisposable
{
    private readonly ConnectionFactory _connectionFactory;

    private readonly ILogger<RabbitMqConnectionProvider> _logger;

    private readonly SemaphoreSlim _connectionLock = new(1, 1);

    private IConnection? _connection;

    public RabbitMqConnectionProvider
    (IOptions<RabbitMqOptions> options,
        ILogger<RabbitMqConnectionProvider> logger
    )
    {
        _logger = logger;
        var settings = options.Value;

        _connectionFactory = new ConnectionFactory
        {
            HostName = settings.HostName,
            Port = settings.Port,
            VirtualHost = settings.VirtualHost,
            UserName = settings.UserName,
            Password = settings.Password,

            AutomaticRecoveryEnabled = true,
            TopologyRecoveryEnabled = true,

            NetworkRecoveryInterval = TimeSpan.FromSeconds(5)
        };
    }

    public async Task<IConnection> GetConnectionAsync(CancellationToken cancellationToken = default)
    {
        await _connectionLock.WaitAsync(cancellationToken);

        try
        {

            if (_connection is not null)
            {
                return _connection;
            }

            _logger.LogInformation("Establishing RabbitMQ connection...");

            _connection = await _connectionFactory.CreateConnectionAsync(cancellationToken);

            _logger.LogInformation("RabbitMQ connection established successfully.");

            return _connection;
        }
        finally
        {
            _connectionLock.Release();
        }
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            if (_connection is not null)
            {
                _logger.LogInformation("Disposing RabbitMQ connection...");

                await _connection.DisposeAsync();

                _logger.LogInformation("RabbitMQ connection disposed successfully.");
            }
        }
        finally
        {
            _connectionLock.Dispose();
        }
    }
}
