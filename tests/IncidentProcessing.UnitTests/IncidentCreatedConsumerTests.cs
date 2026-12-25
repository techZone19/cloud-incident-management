
using CloudIncidentManagement.Contracts.Events;
using IncidentProcessing.Worker.Messaging;
using IncidentProcessing.Worker.Processing;
using MassTransit;
using MassTransit.Testing;
using Microsoft.Extensions.DependencyInjection;
using Moq;

namespace IncidentProcessing.UnitTests;

public sealed class IncidentCreatedConsumerTests
{
    [Fact]
    public async Task Consume_WhenIncidentIsValid_ProcessesIncident()
    {
        var processor = CreateProcessor();
        await using var provider = await CreateProvider(processor);
        var harness = provider.GetRequiredService<ITestHarness>();
        var incidentEvent = CreateIncidentEvent();

        await harness.Bus.Publish(incidentEvent);

        Assert.True(await harness.Consumed.Any<IncidentCreatedEvent>(
            x => x.Context.Message.EventId == incidentEvent.EventId));

        processor.Verify(
            x => x.ProcessAsync(
                incidentEvent,
                It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task Consume_WhenTransientFailureRecovers_RetriesAndSucceeds()
    {
        var processor = CreateProcessor();
        var attempts = 0;

        processor
            .Setup(x => x.ProcessAsync(
                It.IsAny<IncidentCreatedEvent>(),
                It.IsAny<CancellationToken>()))
            .Returns((IncidentCreatedEvent _, CancellationToken _) =>
            {
                attempts++;

                return attempts < 3
                    ? Task.FromException(
                        new TransientIncidentProcessingException(
                            "Temporary database failure."))
                    : Task.CompletedTask;
            });

        await using var provider = await CreateProvider(processor);
        var harness = provider.GetRequiredService<ITestHarness>();
        var incidentEvent = CreateIncidentEvent();

        await harness.Bus.Publish(incidentEvent);

        Assert.True(await harness.Consumed.Any<IncidentCreatedEvent>(
            x => x.Context.Message.EventId == incidentEvent.EventId));

        Assert.Equal(3, attempts);
    }

    [Fact]
    public async Task Consume_WhenTransientRetriesAreExhausted_PublishesFault()
    {
        var processor = CreateProcessor();
        var attempts = 0;

        processor
            .Setup(x => x.ProcessAsync(
                It.IsAny<IncidentCreatedEvent>(),
                It.IsAny<CancellationToken>()))
            .Returns((IncidentCreatedEvent _, CancellationToken _) =>
            {
                attempts++;

                return Task.FromException(
                    new TransientIncidentProcessingException(
                        "Database remains unavailable."));
            });

        await using var provider = await CreateProvider(processor);
        var harness = provider.GetRequiredService<ITestHarness>();
        var incidentEvent = CreateIncidentEvent();

        await harness.Bus.Publish(incidentEvent);

        Assert.True(await harness.Published.Any<Fault<IncidentCreatedEvent>>(
            x => x.Context.Message.Message.EventId == incidentEvent.EventId));

        Assert.Equal(3, attempts);
    }

    [Fact]
    public async Task Consume_WhenPermanentFailureOccurs_DoesNotRetry()
    {
        var processor = CreateProcessor();
        var attempts = 0;

        processor
            .Setup(x => x.ProcessAsync(
                It.IsAny<IncidentCreatedEvent>(),
                It.IsAny<CancellationToken>()))
            .Returns((IncidentCreatedEvent _, CancellationToken _) =>
            {
                attempts++;

                return Task.FromException(
                    new PermanentIncidentProcessingException(
                        "Permanent processing failure."));
            });

        await using var provider = await CreateProvider(processor);
        var harness = provider.GetRequiredService<ITestHarness>();
        var incidentEvent = CreateIncidentEvent();

        await harness.Bus.Publish(incidentEvent);

        Assert.True(await harness.Published.Any<Fault<IncidentCreatedEvent>>(
            x => x.Context.Message.Message.EventId == incidentEvent.EventId));

        Assert.Equal(1, attempts);
    }

    [Fact]
    public async Task Consume_WhenEventIsInvalid_DoesNotProcessOrRetry()
    {
        var processor = CreateProcessor();
        var incidentEvent = CreateIncidentEvent(Guid.Empty);

        await using var provider = await CreateProvider(processor);
        var harness = provider.GetRequiredService<ITestHarness>();

        await harness.Bus.Publish(incidentEvent);

        Assert.True(await harness.Published.Any<Fault<IncidentCreatedEvent>>(
            x => x.Context.Message.Message.EventId == incidentEvent.EventId));

        processor.Verify(
            x => x.ProcessAsync(
                It.IsAny<IncidentCreatedEvent>(),
                It.IsAny<CancellationToken>()),
            Times.Never);
    }

    private static Mock<IIncidentProcessor> CreateProcessor()
    {
        var processor = new Mock<IIncidentProcessor>();

        processor
            .Setup(x => x.ProcessAsync(
                It.IsAny<IncidentCreatedEvent>(),
                It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        return processor;
    }

    private static async Task<ServiceProvider> CreateProvider(
        Mock<IIncidentProcessor> processor)
    {
        var services = new ServiceCollection();

        services.AddLogging();
        services.AddScoped<IIncidentProcessor>(_ => processor.Object);

        services.AddMassTransitTestHarness(x =>
        {
            x.AddConsumer<IncidentCreatedConsumer>();

            x.AddConfigureEndpointsCallback((_, _, endpoint) =>
            {
                endpoint.UseMessageRetry(retry =>
                {
                    retry.Handle<TransientIncidentProcessingException>();

                    retry.Intervals(
                        TimeSpan.FromSeconds(1),
                        TimeSpan.FromSeconds(2));
                });
            });
        });

        var provider = services.BuildServiceProvider(true);

        await provider.GetRequiredService<ITestHarness>().Start();

        return provider;
    }

    private static IncidentCreatedEvent CreateIncidentEvent(Guid? eventId = null)
    {
        return new IncidentCreatedEvent(
            eventId ?? Guid.NewGuid(),
            "AzureAppService",
            "Critical",
            "Database connection timeout",
            DateTimeOffset.UtcNow);
    }
}
