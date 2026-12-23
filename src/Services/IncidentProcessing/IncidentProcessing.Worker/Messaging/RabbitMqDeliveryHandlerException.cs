namespace IncidentProcessing.Worker.Messaging;

public sealed class RabbitMqDeliveryHandlerException : Exception
{
    public RabbitMqDeliveryHandlerException(Exception innerException)
        : base("The RabbitMQ delivery handler failed.", innerException)
    {
    }
}
