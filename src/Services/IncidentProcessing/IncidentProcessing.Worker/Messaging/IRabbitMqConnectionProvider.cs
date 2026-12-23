using RabbitMQ.Client;

namespace IncidentProcessing.Worker.Messaging;

public interface IRabbitMqConnectionProvider
{
    Task<IConnection> GetConnectionAsync(
        CancellationToken cancellationToken = default);
}
