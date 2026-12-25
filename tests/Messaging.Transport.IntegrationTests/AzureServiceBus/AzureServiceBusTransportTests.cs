
using CloudIncidentManagement.Contracts.Events;
using Messaging.Transport.IntegrationTests.Infrastructure;
using Xunit;

namespace Messaging.Transport.IntegrationTests.AzureServiceBus;

[Collection(AzureServiceBusTransportCollection.Name)]
[Trait("Transport", "AzureServiceBus")]
public sealed class AzureServiceBusTransportTests(
    AzureServiceBusTransportFixture fixture)
{
    [Fact]
    public async Task PublishAsync_ShouldDeliverIncidentToConsumer()
    {
        var incidentEvent = new IncidentCreatedEvent(
            Guid.NewGuid(),
            "Messaging.Transport.IntegrationTests",
            "High",
            "Azure Service Bus transport integration test",
            DateTimeOffset.UtcNow);

        var probe = fixture.Processor.Expect(incidentEvent.EventId);

        await fixture.Publisher.PublishAsync(incidentEvent);

        var processed = await probe.Processed.Task.WaitAsync(
            MessagingTestTimeouts.MessageDelivery);

        Assert.Equal(incidentEvent, processed);
        Assert.Equal(1, probe.AttemptCount);
    }

    [Fact]
    public async Task PublishAsync_ShouldRetryTransientFailures()
    {
        var incidentEvent = new IncidentCreatedEvent(
            Guid.NewGuid(),
            "Messaging.Transport.IntegrationTests",
            "High",
            "Azure Service Bus retry integration test",
            DateTimeOffset.UtcNow);

        var probe = fixture.Processor.Expect(
            incidentEvent.EventId,
            transientFailures: 2);

        await fixture.Publisher.PublishAsync(incidentEvent);

        var processed = await probe.Processed.Task.WaitAsync(
            MessagingTestTimeouts.MessageDelivery);

        Assert.Equal(incidentEvent, processed);
        Assert.Equal(3, probe.AttemptCount);
    }
}
