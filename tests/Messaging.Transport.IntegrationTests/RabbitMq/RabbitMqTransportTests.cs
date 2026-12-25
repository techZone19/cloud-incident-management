
using CloudIncidentManagement.Contracts.Events;
using Messaging.Transport.IntegrationTests.Infrastructure;
using Xunit;

namespace Messaging.Transport.IntegrationTests.RabbitMq;

[Collection(RabbitMqTransportCollection.Name)]
[Trait("Transport", "RabbitMQ")]
public sealed class RabbitMqTransportTests
{
    private readonly RabbitMqTransportFixture _fixture;

    public RabbitMqTransportTests(
        RabbitMqTransportFixture fixture)
    {
        _fixture = fixture;
    }

    [Fact]
    public async Task PublishAsync_ShouldDeliverIncidentToConsumer()
    {
        var incident = CreateIncident();

        var probe = _fixture.Processor.Expect(incident.EventId);

        using var timeout =
            new CancellationTokenSource(
                MessagingTestTimeouts.MessageDelivery);

        await _fixture.Publisher.PublishAsync(
            incident,
            timeout.Token);

        var processed = await probe.Processed.Task.WaitAsync(
            timeout.Token);

        Assert.Equal(incident, processed);
        Assert.Equal(1, probe.AttemptCount);
    }

    [Fact]
    public async Task PublishAsync_ShouldRetryTransientFailures()
    {
        var incident = CreateIncident();

        var probe = _fixture.Processor.Expect(
            incident.EventId,
            transientFailures: 2);

        using var timeout =
            new CancellationTokenSource(
                MessagingTestTimeouts.MessageDelivery);

        await _fixture.Publisher.PublishAsync(
            incident,
            timeout.Token);

        var processed = await probe.Processed.Task.WaitAsync(
            timeout.Token);

        Assert.Equal(incident, processed);

        // Initial attempt + two configured retries.
        Assert.Equal(3, probe.AttemptCount);
    }

    private static IncidentCreatedEvent CreateIncident()
    {
        return new IncidentCreatedEvent(
            Guid.NewGuid(),
            "Messaging.Transport.IntegrationTests",
            "High",
            "RabbitMQ transport integration test",
            DateTimeOffset.UtcNow);
    }
}
