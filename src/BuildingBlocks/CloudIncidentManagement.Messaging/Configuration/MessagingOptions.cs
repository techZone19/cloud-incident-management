using Microsoft.Extensions.Configuration;

namespace CloudIncidentManagement.Messaging.Configuration;

public sealed class MessagingOptions
{
    public const string SectionName = "Messaging";

    public const string RabbitMq = "RabbitMQ";

    public const string AzureServiceBus = "AzureServiceBus";

    public string Transport { get; set; } = RabbitMq;
}

public enum MessagingTransport
{
    RabbitMq,
    AzureServiceBus
}

public static class MessagingTransportResolver
{
    public static MessagingTransport Resolve(IConfiguration configuration)
    {
        var transport = configuration[
            $"{MessagingOptions.SectionName}:Transport"];

        if (string.IsNullOrWhiteSpace(transport) ||
            string.Equals(
                transport.Trim(),
                MessagingOptions.RabbitMq,
                StringComparison.OrdinalIgnoreCase))
        {
            return MessagingTransport.RabbitMq;
        }

        if (string.Equals(
            transport.Trim(),
            MessagingOptions.AzureServiceBus,
            StringComparison.OrdinalIgnoreCase))
        {
            return MessagingTransport.AzureServiceBus;
        }

        throw new InvalidOperationException(
            $"Unsupported messaging transport: {transport}");
    }

    public static bool IsSupported(string? transport)
    {
        return string.IsNullOrWhiteSpace(transport) ||
               string.Equals(
                   transport.Trim(),
                   MessagingOptions.RabbitMq,
                   StringComparison.OrdinalIgnoreCase) ||
               string.Equals(
                   transport.Trim(),
                   MessagingOptions.AzureServiceBus,
                   StringComparison.OrdinalIgnoreCase);
    }
}
