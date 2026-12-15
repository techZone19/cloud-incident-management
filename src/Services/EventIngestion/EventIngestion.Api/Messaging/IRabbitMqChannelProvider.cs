using RabbitMQ.Client;

namespace EventIngestion.Api.Messaging;

public interface IRabbitMqChannelProvider
{
    Task ExecuteAsync(
        Func<IChannel, CancellationToken, Task> operation,
        CancellationToken cancellationToken = default);
}