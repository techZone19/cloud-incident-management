namespace IncidentProcessing.Worker.Messaging;

public sealed class RabbitMqConnectionLifecycleException : InvalidOperationException
{
    public RabbitMqConnectionLifecycleException(
        string message,
        Exception? innerException = null)
        : base(message, innerException)
    {
    }
}
