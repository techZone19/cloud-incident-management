namespace IncidentProcessing.Worker.Configuration;

public sealed class RabbitMqOptions
{
    public const string SectionName = "RabbitMQ";

    public string HostName { get; set; } = string.Empty;

    public int Port { get; set; } = 5672;

    public string VirtualHost { get; set; } = "/";

    public string UserName { get; set; } = string.Empty;

    public string Password { get; set; } = string.Empty;

    public string QueueName { get; set; } = string.Empty;

    public ushort PrefetchCount { get; set; } = 10;

    public TimeSpan ProcessingDrainTimeout { get; set; } =
        TimeSpan.FromSeconds(10);
}
