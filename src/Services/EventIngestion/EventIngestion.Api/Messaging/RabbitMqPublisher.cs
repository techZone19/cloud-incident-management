using System;
using System.Text.Json;
using EventIngestion.Api.Configuration;
using CloudIncidentManagement.Contracts.Events;
using Microsoft.Extensions.Options;
using RabbitMQ.Client;

namespace EventIngestion.Api.Messaging;

public sealed partial class RabbitMqPublisher : IEventPublisher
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

        var body = JsonSerializer.SerializeToUtf8Bytes(
            incidentEvent, SerializerOptions);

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

        LogIncidentPublished(
          incidentEvent.EventId,
          _options.ExchangeName,
          _options.RoutingKey);
    }

    [LoggerMessage(
    Level = LogLevel.Information,
    Message = "Incident event {IncidentEventId} published to exchange {ExchangeName} with routing key {RoutingKey}")]
    private partial void LogIncidentPublished(
    Guid incidentEventId,
    string exchangeName,
    string routingKey);

}
