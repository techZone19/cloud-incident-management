using RabbitMQ.Client;

namespace EventIngestion.RabbitMq.IntegrationTests.Configuration;

internal static class RabbitMqTestConfiguration
{
    public static ConnectionFactory CreateConnectionFactory()
    {
        return CreateConnectionFactory(
            "RABBITMQ_PUBLISHER_USER",
            "RABBITMQ_PUBLISHER_PASSWORD");
    }

    public static ConnectionFactory CreateConsumerConnectionFactory()
    {
        return CreateConnectionFactory(
            "RABBITMQ_CONSUMER_USER",
            "RABBITMQ_CONSUMER_PASSWORD");
    }

    public static ConnectionFactory CreateAdminConnectionFactory()
    {
        return CreateConnectionFactory(
            "RABBITMQ_ADMIN_USER",
            "RABBITMQ_ADMIN_PASSWORD");
    }

    private static ConnectionFactory CreateConnectionFactory(
        string userNameVariable,
        string passwordVariable)
    {
        return new ConnectionFactory
        {
            HostName = "localhost",
            Port = GetTestAmqpPort(),
            VirtualHost = "/",

            UserName = GetRequiredVariable(userNameVariable),

            Password = GetRequiredVariable(passwordVariable),

            AutomaticRecoveryEnabled = false
        };
    }

    private static int GetTestAmqpPort()
    {
        var value = Environment.GetEnvironmentVariable(
            "RABBITMQ_TEST_AMQP_PORT");

        if (value is null)
        {
            return 5672;
        }

        if (!int.TryParse(value, out var port) || port is < 1 or > 65535)
        {
            throw new InvalidOperationException(
                "RABBITMQ_TEST_AMQP_PORT must be a valid TCP port between 1 and 65535.");
        }

        return port;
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