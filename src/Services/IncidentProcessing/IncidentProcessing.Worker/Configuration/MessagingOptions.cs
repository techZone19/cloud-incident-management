using System;

namespace IncidentProcessing.Worker.Configuration;

public sealed class MessagingOptions
{
    public const string SectionName = "Messaging";

    public const string RabbitMq = "RabbitMQ";

    public const string AzureServiceBus = "AzureServiceBus";

    public string Transport { get; set; } = RabbitMq;
}
