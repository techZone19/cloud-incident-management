
namespace Messaging.Transport.IntegrationTests.Configuration;

internal sealed record RabbitMqTestCredentials(
    string UserName,
    string Password);

internal sealed record RabbitMqTestSettings(
    string HostName,
    int Port,
    string VirtualHost,
    RabbitMqTestCredentials Publisher,
    RabbitMqTestCredentials Consumer,
    RabbitMqTestCredentials Admin)
{
    public static RabbitMqTestSettings Load()
    {
        var portValue = TestEnvironment.Required(
            "RABBITMQ_TEST_AMQP_PORT");

        if (!int.TryParse(portValue, out var port) ||
            port is < 1 or > 65535)
        {
            throw new InvalidOperationException(
                "RABBITMQ_TEST_AMQP_PORT must be a valid TCP port.");
        }

        return new RabbitMqTestSettings(
            TestEnvironment.Required("RABBITMQ_TEST_HOST"),
            port,
            TestEnvironment.Required("RABBITMQ_TEST_VIRTUAL_HOST"),
            new RabbitMqTestCredentials(
                TestEnvironment.Required("RABBITMQ_PUBLISHER_USER"),
                TestEnvironment.Required("RABBITMQ_PUBLISHER_PASSWORD")),
            new RabbitMqTestCredentials(
                TestEnvironment.Required("RABBITMQ_CONSUMER_USER"),
                TestEnvironment.Required("RABBITMQ_CONSUMER_PASSWORD")),
            new RabbitMqTestCredentials(
                TestEnvironment.Required("RABBITMQ_ADMIN_USER"),
                TestEnvironment.Required("RABBITMQ_ADMIN_PASSWORD")));
    }
}

internal sealed record AzureServiceBusTestSettings(
    string EmulatorHost,
    string ConnectionString,
    string AdministrationConnectionString,
    string TopicName,
    string SubscriptionPrefix)
{
    public static AzureServiceBusTestSettings Load()
    {
        return new AzureServiceBusTestSettings(
            TestEnvironment.Required("ASB_TEST_EMULATOR_HOST"),
            TestEnvironment.Required("ASB_TEST_CONNECTION_STRING"),
            TestEnvironment.Required("ASB_TEST_ADMIN_CONNECTION_STRING"),
            TestEnvironment.Required("ASB_TEST_TOPIC_NAME"),
            TestEnvironment.Required("ASB_TEST_SUBSCRIPTION_PREFIX"));
    }
}

internal static class TestEnvironment
{
    public static string Required(string name)
    {
        var value = Environment.GetEnvironmentVariable(name);

        if (string.IsNullOrWhiteSpace(value))
        {
            throw new InvalidOperationException(
                $"Required test environment variable '{name}' is missing.");
        }

        return value;
    }
}
