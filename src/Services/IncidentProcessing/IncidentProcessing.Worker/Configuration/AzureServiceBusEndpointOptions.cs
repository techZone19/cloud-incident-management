namespace IncidentProcessing.Worker.Configuration;

public sealed class AzureServiceBusEndpointOptions
{
    public const string SectionName = "AzureServiceBus";

    public string SubscriptionName { get; set; } = "incident-processing";

    public ushort PrefetchCount { get; set; } = 10;
}
