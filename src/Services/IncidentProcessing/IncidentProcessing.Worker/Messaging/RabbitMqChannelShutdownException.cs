using RabbitMQ.Client;
using RabbitMQ.Client.Events;

namespace IncidentProcessing.Worker.Messaging;

public sealed class RabbitMqChannelShutdownException : Exception
{
    public RabbitMqChannelShutdownException(ShutdownEventArgs shutdown)
        : base(
            $"RabbitMQ channel shut down with reply code {shutdown.ReplyCode}: {shutdown.ReplyText}",
            shutdown.Exception)
    {
        Initiator = shutdown.Initiator;
        ReplyCode = shutdown.ReplyCode;
        ReplyText = shutdown.ReplyText;
    }

    public ShutdownInitiator Initiator { get; }

    public ushort ReplyCode { get; }

    public string ReplyText { get; }
}
