using IncidentProcessing.Worker.Messaging;
using Microsoft.Extensions.DependencyInjection;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;

namespace IncidentProcessing.Worker;

public sealed class Worker(
    RabbitMqConsumerSupervisor supervisor,
    IServiceScopeFactory scopeFactory) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await supervisor.RunAsync(HandleDeliveryAsync, stoppingToken);
    }

    private async Task HandleDeliveryAsync(
        IChannel channel,
        BasicDeliverEventArgs delivery,
        CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var handler = scope.ServiceProvider
            .GetRequiredService<IncidentMessageHandler>();

        await handler.HandleAsync(channel, delivery, cancellationToken);
    }
}
