namespace IncidentProcessing.Worker.Messaging;

public sealed class RabbitMqConsumerCancelledException : Exception
{
    public RabbitMqConsumerCancelledException(IEnumerable<string> consumerTags)
        : base("RabbitMQ cancelled the consumer subscription.")
    {
        ConsumerTags = Array.AsReadOnly(consumerTags.ToArray());
    }

    public IReadOnlyList<string> ConsumerTags { get; }
}
