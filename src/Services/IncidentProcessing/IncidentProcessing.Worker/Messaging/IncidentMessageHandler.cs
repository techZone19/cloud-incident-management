using IncidentProcessing.Worker.Parsing;
using IncidentProcessing.Worker.Processing;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;

namespace IncidentProcessing.Worker.Messaging;

public sealed class IncidentMessageHandler
{
    private readonly IIncidentProcessor _incidentProcessor;
    private readonly IncidentProcessingRetryPolicy _retryPolicy;
    private readonly ILogger<IncidentMessageHandler> _logger;

    public IncidentMessageHandler(
        IIncidentProcessor incidentProcessor,
        IncidentProcessingRetryPolicy retryPolicy,
        ILogger<IncidentMessageHandler> logger)
    {
        _incidentProcessor = incidentProcessor;
        _retryPolicy = retryPolicy;
        _logger = logger;
    }

    public async Task HandleAsync(
        IChannel channel,
        BasicDeliverEventArgs delivery,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (!IncidentEventParser.TryParse(
                delivery.Body,
                out var incidentEvent,
                out var failureReason))
        {
            _logger.LogWarning(
                "Rejecting invalid incident message: {ValidationFailureReason}",
                failureReason);

            await channel.BasicNackAsync(
                delivery.DeliveryTag,
                multiple: false,
                requeue: false,
                cancellationToken);
            return;
        }

        try
        {
            await _retryPolicy.ExecuteAsync(
                token => _incidentProcessor.ProcessAsync(incidentEvent, token),
                cancellationToken);
        }
        catch (PermanentIncidentProcessingException exception)
        {
            _logger.LogError(
                exception,
                "Permanent incident processing failure for event; rejecting the message.");

            await channel.BasicNackAsync(
                delivery.DeliveryTag,
                multiple: false,
                requeue: false,
                cancellationToken);

            return;
        }
        catch (TransientIncidentProcessingException)
        {
            cancellationToken.ThrowIfCancellationRequested();

            _logger.LogError(
                "Incident processing failed after transient retries; rejecting the message.");

            await channel.BasicNackAsync(
                delivery.DeliveryTag,
                multiple: false,
                requeue: false,
                cancellationToken);
            return;
        }

        await channel.BasicAckAsync(
            delivery.DeliveryTag,
            multiple: false,
            cancellationToken);
    }
}
