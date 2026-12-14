using System;
using System.Text.Json;
using EventIngestion.Api.Configuration;
using EventIngestion.Api.Contracts;
using Microsoft.Extensions.Options;
using RabbitMQ.Client;

namespace EventIngestion.Api.Messaging;

public sealed class RabbitMqPublisher : IEventPublisher
{
    private readonly IRabbitMqChannelProvider _channelProvider;
    private readonly RabbitMqOptions _options;
    private readonly ILogger<RabbitMqPublisher> _logger;

    private static readonly JsonSerializerOptions SerializerOptions =
                        new(JsonSerializerDefaults.Web);

    public RabbitMqPublisher(
        IRabbitMqChannelProvider channelProvider,
        IOptions<RabbitMqOptions> options,
        ILogger<RabbitMqPublisher> logger)
    {
        _channelProvider = channelProvider;
        _options = options.Value;
        _logger = logger;
    }

    public async Task PublishAsync(
        IncidentCreatedEvent incidentEvent,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(incidentEvent);

        var body = JsonSerializer.SerializeToUtf8Bytes(incidentEvent, SerializerOptions);

        await _channelProvider.ExecuteAsync(
            async (channel, ct) =>
            {
                var properties = new BasicProperties
                {
                    ContentType = "application/json",
                    ContentEncoding = "utf-8",
                    Persistent = true,
                    MessageId = incidentEvent.EventId.ToString(),
                    Type = nameof(IncidentCreatedEvent)
                };

                await _channelProvider.ExecuteAsync(
                    async (channel, token) =>
                    {
                        await channel.BasicPublishAsync(
                             exchange: _options.ExchangeName,
                             routingKey: _options.RoutingKey,
                             mandatory: true,
                             basicProperties: properties,
                             body: body,
                             cancellationToken: token);
                    },
                    cancellationToken);
            },
            cancellationToken);

        _logger.LogInformation(
       "Incident event {EventId} published to exchange {ExchangeName} with routing key {RoutingKey}",
       incidentEvent.EventId,
       _options.ExchangeName,
       _options.RoutingKey);
    }

}
