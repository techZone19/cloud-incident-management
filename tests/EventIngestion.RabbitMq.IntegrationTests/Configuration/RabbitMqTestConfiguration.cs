using RabbitMQ.Client;

namespace EventIngestion.RabbitMq.IntegrationTests.Configuration;

internal static class RabbitMqTestConfiguration
{
    public static ConnectionFactory CreateConnectionFactory()
    {
        return new ConnectionFactory
        {
            HostName = "localhost",
            Port = 5672,
            VirtualHost = "/",

            UserName = GetRequiredVariable(
                "RABBITMQ_PUBLISHER_USER"),

            Password = GetRequiredVariable(
                "RABBITMQ_PUBLISHER_PASSWORD"),

            AutomaticRecoveryEnabled = false
        };
    }

    private static string GetRequiredVariable(string name)
    {
        var value = Environment.GetEnvironmentVariable(name);

        if (string.IsNullOrWhiteSpace(value))
        {
            throw new InvalidOperationException(
                $"Required environment variable '{name}' is missing.");
        }

        return value;
    }
}