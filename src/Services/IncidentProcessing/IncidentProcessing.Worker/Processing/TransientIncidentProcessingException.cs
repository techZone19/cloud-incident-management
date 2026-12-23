namespace IncidentProcessing.Worker.Processing;

public sealed class TransientIncidentProcessingException : Exception
{
    public TransientIncidentProcessingException(
        string message,
        Exception? innerException = null)
        : base(message, innerException)
    {
    }
}
