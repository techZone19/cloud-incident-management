using System.Text;
using System.Text.Json;
using EventIngestion.RabbitMq.IntegrationTests.Configuration;
using RabbitMQ.Client;

namespace EventIngestion.RabbitMq.IntegrationTests;

public class RabbitMqDeadLetterTests
{
    private const int RequiredIsolatedPort = 5673;
    private static readonly TimeSpan TestTimeout = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan PollingInterval = TimeSpan.FromMilliseconds(100);

    [OptInDeadLetterFact]
    public async Task RejectedPersistentMessage_IsRoutedToDeadLetterQueue()
    {
        EnsureIsolatedPortIsExplicitlyConfigured();

        using var timeout = new CancellationTokenSource(TestTimeout);
        var cancellationToken = timeout.Token;

        var adminFactory =
            RabbitMqTestConfiguration.CreateAdminConnectionFactory();

        Assert.Equal(RequiredIsolatedPort, adminFactory.Port);

        await using var adminConnection =
            await adminFactory.CreateConnectionAsync(cancellationToken);
        await using var adminChannel =
            await adminConnection.CreateChannelAsync(
                cancellationToken: cancellationToken);

        AssertQueueIsEmptyAndHasNoConsumers(
            await adminChannel.QueueDeclarePassiveAsync(
                "incidents.queue",
                cancellationToken),
            "incidents.queue");

        AssertQueueIsEmptyAndHasNoConsumers(
            await adminChannel.QueueDeclarePassiveAsync(
                "incidents.dlq",
                cancellationToken),
            "incidents.dlq");

        var messageId = Guid.NewGuid().ToString("N");
        var payload = JsonSerializer.SerializeToUtf8Bytes(
            new
            {
                testId = messageId,
                message = "Dead-letter integration test message."
            },
            JsonSerializerOptions.Web);

        var publisherFactory =
            RabbitMqTestConfiguration.CreateConnectionFactory();
        await using var publisherConnection =
            await publisherFactory.CreateConnectionAsync(cancellationToken);
        await using var publisherChannel =
            await publisherConnection.CreateChannelAsync(
                new CreateChannelOptions(
                    publisherConfirmationsEnabled: true,
                    publisherConfirmationTrackingEnabled: true),
                cancellationToken);

        var properties = new BasicProperties
        {
            ContentType = "application/json",
            MessageId = messageId,
            Persistent = true
        };

        await publisherChannel.BasicPublishAsync(
            exchange: "incidents.exchange",
            routingKey: "incident.created",
            mandatory: true,
            basicProperties: properties,
            body: payload,
            cancellationToken: cancellationToken);

        var consumerFactory =
            RabbitMqTestConfiguration.CreateConsumerConnectionFactory();
        await using var consumerConnection =
            await consumerFactory.CreateConnectionAsync(cancellationToken);
        await using var consumerChannel =
            await consumerConnection.CreateChannelAsync(
                cancellationToken: cancellationToken);

        var mainQueueMessage = await WaitForMessageAsync(
            consumerChannel,
            "incidents.queue",
            cancellationToken);

        Assert.Equal(messageId, mainQueueMessage.BasicProperties.MessageId);
        Assert.Equal(payload, mainQueueMessage.Body.ToArray());

        await consumerChannel.BasicNackAsync(
            deliveryTag: mainQueueMessage.DeliveryTag,
            multiple: false,
            requeue: false,
            cancellationToken: cancellationToken);

        var deadLetterMessage = await WaitForMessageAsync(
            adminChannel,
            "incidents.dlq",
            cancellationToken);

        Assert.Equal(messageId, deadLetterMessage.BasicProperties.MessageId);
        Assert.Equal(payload, deadLetterMessage.Body.ToArray());

        await adminChannel.BasicAckAsync(
            deliveryTag: deadLetterMessage.DeliveryTag,
            multiple: false,
            cancellationToken: cancellationToken);
    }

    private static void EnsureIsolatedPortIsExplicitlyConfigured()
    {
        var configuredPort = Environment.GetEnvironmentVariable(
            "RABBITMQ_TEST_AMQP_PORT");

        if (!int.TryParse(configuredPort, out var port) ||
            port != RequiredIsolatedPort)
        {
            throw new InvalidOperationException(
                "The dead-letter test requires RABBITMQ_TEST_AMQP_PORT to be explicitly set to 5673; refusing to connect to the default broker port.");
        }
    }

    private static void AssertQueueIsEmptyAndHasNoConsumers(
        QueueDeclareOk queue,
        string queueName)
    {
        Assert.True(
            queue.MessageCount == 0,
            $"Queue '{queueName}' must be empty before the test runs.");
        Assert.True(
            queue.ConsumerCount == 0,
            $"Queue '{queueName}' must have no consumers before the test runs.");
    }

    private static async Task<BasicGetResult> WaitForMessageAsync(
        IChannel channel,
        string queueName,
        CancellationToken cancellationToken)
    {
        using var pollingTimer = new PeriodicTimer(PollingInterval);

        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var message = await channel.BasicGetAsync(
                queue: queueName,
                autoAck: false,
                cancellationToken: cancellationToken);

            if (message is not null)
            {
                return message;
            }

            await pollingTimer.WaitForNextTickAsync(cancellationToken);
        }
    }
}

public sealed class OptInDeadLetterFactAttribute : FactAttribute
{
    public OptInDeadLetterFactAttribute()
    {
        if (!string.Equals(
                Environment.GetEnvironmentVariable("RABBITMQ_RUN_DLQ_TESTS"),
                "true",
                StringComparison.OrdinalIgnoreCase))
        {
            Skip = "Set RABBITMQ_RUN_DLQ_TESTS=true to run the isolated dead-letter integration test.";
        }
    }
}
