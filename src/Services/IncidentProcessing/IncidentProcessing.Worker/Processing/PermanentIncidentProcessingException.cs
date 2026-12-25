namespace IncidentProcessing.Worker.Processing;

public sealed class PermanentIncidentProcessingException : Exception
{
    public PermanentIncidentProcessingException(
        string message,
        Exception? innerException = null)
        : base(message, innerException)
    {
    }
}
