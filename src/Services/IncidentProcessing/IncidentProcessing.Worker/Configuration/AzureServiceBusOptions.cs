
namespace IncidentProcessing.Worker.Configuration;

public sealed class AzureServiceBusOptions
{
    public const string SectionName = "AzureServiceBus";

    public string ConnectionString { get; set; } = string.Empty;

    public string FullyQualifiedNamespace { get; set; } = string.Empty;

    public string SubscriptionName { get; set; } = "incident-processing";

    public ushort PrefetchCount { get; set; } = 10;

    public string AdministrationConnectionString { get; set; } = string.Empty;

    public string EmulatorHost { get; set; } = "127.0.0.2";

    public bool UseEmulator { get; set; }
}
