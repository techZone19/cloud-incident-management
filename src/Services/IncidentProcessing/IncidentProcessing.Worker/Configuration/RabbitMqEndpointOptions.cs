namespace IncidentProcessing.Worker.Configuration;

public sealed class RabbitMqEndpointOptions
{
    public const string SectionName = "RabbitMQ";

    public string QueueName { get; set; } = string.Empty;

    public ushort PrefetchCount { get; set; } = 10;
}
