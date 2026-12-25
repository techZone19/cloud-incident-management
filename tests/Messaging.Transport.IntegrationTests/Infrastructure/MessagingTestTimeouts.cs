namespace Messaging.Transport.IntegrationTests.Infrastructure;

internal static class MessagingTestTimeouts
{
    public static readonly TimeSpan BrokerReadiness =
        TimeSpan.FromSeconds(60);

    public static readonly TimeSpan MessageDelivery =
        TimeSpan.FromSeconds(30);

    public static readonly TimeSpan TestExecution =
        TimeSpan.FromSeconds(90);
}
