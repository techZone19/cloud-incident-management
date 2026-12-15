using System;
using RabbitMQ.Client;

namespace EventIngestion.Api.Messaging;

public interface IRabbitMqConnectionProvider
{
    Task<IConnection> GetConnectionAsync(CancellationToken cancellationToken = default);
}
