namespace IncidentProcessing.Worker.Messaging;

public sealed class RabbitMqConsumerTerminalShutdownException : Exception
{
    public RabbitMqConsumerTerminalShutdownException(
        string message,
        Exception? innerException = null)
        : base(message, innerException)
    {
    }
}
