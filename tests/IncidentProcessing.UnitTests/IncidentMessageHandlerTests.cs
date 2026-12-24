using System.Text;
using System.Text.Json;
using CloudIncidentManagement.Contracts.Events;
using IncidentProcessing.Worker.Configuration;
using IncidentProcessing.Worker.Messaging;
using IncidentProcessing.Worker.Processing;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;

namespace IncidentProcessing.UnitTests;

public class IncidentMessageHandlerTests
{
    [Fact]
    public async Task HandleAsync_WithValidMessage_ProcessesAndAcknowledgesExactlyOnce()
    {
        var channel = CreateChannelMock();
        var processor = CreateProcessorMock();
        var incidentEvent = CreateIncidentEvent();
        var delivery = CreateDelivery(Serialize(incidentEvent));
        using var cancellationSource = new CancellationTokenSource();
        var handler = CreateHandler(processor);

        await handler.HandleAsync(
            channel.Object,
            delivery,
            cancellationSource.Token);

        processor.Verify(
            service => service.ProcessAsync(
                incidentEvent,
                cancellationSource.Token),
            Times.Once);
        channel.Verify(
            mock => mock.BasicAckAsync(
                delivery.DeliveryTag,
                false,
                cancellationSource.Token),
            Times.Once);
        channel.Verify(
            mock => mock.BasicNackAsync(
                It.IsAny<ulong>(),
                It.IsAny<bool>(),
                It.IsAny<bool>(),
                It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task HandleAsync_WhenTransientFailuresRecover_ProcessesAndAcknowledgesOnce()
    {
        var channel = CreateChannelMock();
        var processor = CreateProcessorMock();
        var attempts = 0;
        processor
            .Setup(service => service.ProcessAsync(
                It.IsAny<IncidentCreatedEvent>(),
                It.IsAny<CancellationToken>()))
            .Returns((IncidentCreatedEvent _, CancellationToken _) =>
            {
                attempts++;

                if (attempts < 3)
                {
                    throw new TransientIncidentProcessingException(
                        "Temporary processing failure.");
                }

                return Task.CompletedTask;
            });

        var delivery = CreateDelivery(Serialize(CreateIncidentEvent()));
        var handler = CreateHandler(processor);

        await handler.HandleAsync(
            channel.Object,
            delivery,
            CancellationToken.None);

        Assert.Equal(3, attempts);
        channel.Verify(
            mock => mock.BasicAckAsync(
                delivery.DeliveryTag,
                false,
                CancellationToken.None),
            Times.Once);
        channel.Verify(
            mock => mock.BasicNackAsync(
                It.IsAny<ulong>(),
                It.IsAny<bool>(),
                It.IsAny<bool>(),
                It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task HandleAsync_WhenTransientRetriesAreExhausted_NacksWithoutAcknowledging()
    {
        var channel = CreateChannelMock();
        var processor = CreateProcessorMock();
        var attempts = 0;
        processor
            .Setup(service => service.ProcessAsync(
                It.IsAny<IncidentCreatedEvent>(),
                It.IsAny<CancellationToken>()))
            .Returns((IncidentCreatedEvent _, CancellationToken _) =>
            {
                attempts++;
                throw new TransientIncidentProcessingException(
                    "Temporary processing failure.");
            });

        var delivery = CreateDelivery(Serialize(CreateIncidentEvent()));
        var handler = CreateHandler(processor);

        await handler.HandleAsync(
            channel.Object,
            delivery,
            CancellationToken.None);

        Assert.Equal(3, attempts);
        channel.Verify(
            mock => mock.BasicNackAsync(
                delivery.DeliveryTag,
                false,
                false,
                CancellationToken.None),
            Times.Once);
        channel.Verify(
            mock => mock.BasicAckAsync(
                It.IsAny<ulong>(),
                It.IsAny<bool>(),
                It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task HandleAsync_WhenPermanentProcessingFailure_NacksWithoutRequeue()
    {
        var channel = CreateChannelMock();
        var processor = CreateProcessorMock();
        var attempts = 0;

        processor
            .Setup(service => service.ProcessAsync(
                It.IsAny<IncidentCreatedEvent>(),
                It.IsAny<CancellationToken>()))
            .Returns((IncidentCreatedEvent _, CancellationToken _) =>
            {
                attempts++;

                throw new PermanentIncidentProcessingException(
                    "Permanent database failure.");
            });

        var delivery = CreateDelivery(Serialize(CreateIncidentEvent()));
        var handler = CreateHandler(processor);

        await handler.HandleAsync(
            channel.Object,
            delivery,
            CancellationToken.None);

        Assert.Equal(1, attempts);

        channel.Verify(
            mock => mock.BasicNackAsync(
                delivery.DeliveryTag,
                false,
                false,
                CancellationToken.None),
            Times.Once);

        channel.Verify(
            mock => mock.BasicAckAsync(
                It.IsAny<ulong>(),
                It.IsAny<bool>(),
                It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task HandleAsync_DoesNotAcknowledgeBeforeProcessingCompletes()
    {
        var channel = CreateChannelMock();
        var processor = CreateProcessorMock();
        var processingStarted = new TaskCompletionSource(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var completeProcessing = new TaskCompletionSource(
            TaskCreationOptions.RunContinuationsAsynchronously);
        processor
            .Setup(service => service.ProcessAsync(
                It.IsAny<IncidentCreatedEvent>(),
                It.IsAny<CancellationToken>()))
            .Returns(async () =>
            {
                processingStarted.SetResult();
                await completeProcessing.Task;
            });

        var delivery = CreateDelivery(Serialize(CreateIncidentEvent()));
        var handler = CreateHandler(processor);
        var handlingTask = handler.HandleAsync(
            channel.Object,
            delivery,
            CancellationToken.None);

        try
        {
            await processingStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));

            channel.Verify(
                mock => mock.BasicAckAsync(
                    It.IsAny<ulong>(),
                    It.IsAny<bool>(),
                    It.IsAny<CancellationToken>()),
                Times.Never);
        }
        finally
        {
            completeProcessing.TrySetResult();
        }

        await handlingTask.WaitAsync(TimeSpan.FromSeconds(5));

        channel.Verify(
            mock => mock.BasicAckAsync(
                delivery.DeliveryTag,
                false,
                CancellationToken.None),
            Times.Once);
    }

    [Theory]
    [InlineData("{not-json}")]
    [InlineData("{\"eventId\":\"00000000-0000-0000-0000-000000000001\",\"source\":\" \",\"severity\":\"Critical\",\"message\":\"Test\",\"occurredAtUtc\":\"2026-01-01T00:00:00+00:00\"}")]
    public async Task HandleAsync_WithInvalidOrMalformedMessage_NacksWithoutRequeue(
        string json)
    {
        var channel = CreateChannelMock();
        var processor = CreateProcessorMock();
        var delivery = CreateDelivery(Encoding.UTF8.GetBytes(json));
        var handler = CreateHandler(processor);

        await handler.HandleAsync(
            channel.Object,
            delivery,
            CancellationToken.None);

        channel.Verify(
            mock => mock.BasicNackAsync(
                delivery.DeliveryTag,
                false,
                false,
                CancellationToken.None),
            Times.Once);
        channel.Verify(
            mock => mock.BasicAckAsync(
                It.IsAny<ulong>(),
                It.IsAny<bool>(),
                It.IsAny<CancellationToken>()),
            Times.Never);
        processor.Verify(
            service => service.ProcessAsync(
                It.IsAny<IncidentCreatedEvent>(),
                It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task HandleAsync_WhenProcessingThrows_PropagatesWithoutAcknowledgement()
    {
        var channel = CreateChannelMock();
        var processor = CreateProcessorMock();
        var attempts = 0;
        var exception = new InvalidOperationException("Processing failed.");
        processor
            .Setup(service => service.ProcessAsync(
                It.IsAny<IncidentCreatedEvent>(),
                It.IsAny<CancellationToken>()))
            .Returns((IncidentCreatedEvent _, CancellationToken _) =>
            {
                attempts++;
                throw exception;
            });
        var delivery = CreateDelivery(Serialize(CreateIncidentEvent()));
        var handler = CreateHandler(processor);

        var actualException = await Assert.ThrowsAsync<InvalidOperationException>(
            () => handler.HandleAsync(
                channel.Object,
                delivery,
                CancellationToken.None));

        Assert.Same(exception, actualException);
        Assert.Equal(1, attempts);
        VerifyNoAcknowledgement(channel);
    }

    [Fact]
    public async Task HandleAsync_WhenProcessingIsCancelled_PropagatesWithoutAcknowledgement()
    {
        using var cancellationSource = new CancellationTokenSource();
        var channel = CreateChannelMock();
        var processor = CreateProcessorMock();
        processor
            .Setup(service => service.ProcessAsync(
                It.IsAny<IncidentCreatedEvent>(),
                cancellationSource.Token))
            .Returns(() =>
            {
                cancellationSource.Cancel();
                return Task.FromCanceled(cancellationSource.Token);
            });

        var delivery = CreateDelivery(Serialize(CreateIncidentEvent()));
        var handler = CreateHandler(processor);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => handler.HandleAsync(
                channel.Object,
                delivery,
                cancellationSource.Token));

        processor.Verify(
            service => service.ProcessAsync(
                It.IsAny<IncidentCreatedEvent>(),
                cancellationSource.Token),
            Times.Once);
        VerifyNoAcknowledgement(channel);
    }

    [Fact]
    public async Task HandleAsync_WhenAcknowledgementFails_DoesNotAcknowledgeAgain()
    {
        var channel = CreateChannelMock();
        var processor = CreateProcessorMock();
        var exception = new InvalidOperationException("Acknowledgement failed.");
        var delivery = CreateDelivery(Serialize(CreateIncidentEvent()));
        channel
            .Setup(mock => mock.BasicAckAsync(
                delivery.DeliveryTag,
                false,
                CancellationToken.None))
            .Returns(ValueTask.FromException(exception));

        var handler = CreateHandler(processor);

        var actualException = await Assert.ThrowsAsync<InvalidOperationException>(
            () => handler.HandleAsync(
                channel.Object,
                delivery,
                CancellationToken.None));

        Assert.Same(exception, actualException);
        processor.Verify(
            service => service.ProcessAsync(
                It.IsAny<IncidentCreatedEvent>(),
                CancellationToken.None),
            Times.Once);
        channel.Verify(
            mock => mock.BasicAckAsync(
                delivery.DeliveryTag,
                false,
                CancellationToken.None),
            Times.Once);
        channel.Verify(
            mock => mock.BasicNackAsync(
                It.IsAny<ulong>(),
                It.IsAny<bool>(),
                It.IsAny<bool>(),
                It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task HandleAsync_WhenNegativeAcknowledgementFails_PropagatesFailure()
    {
        var channel = CreateChannelMock();
        var processor = CreateProcessorMock();
        var exception = new InvalidOperationException("NACK failed.");
        var delivery = CreateDelivery(Encoding.UTF8.GetBytes("{not-json}"));
        channel
            .Setup(mock => mock.BasicNackAsync(
                delivery.DeliveryTag,
                false,
                false,
                CancellationToken.None))
            .Returns(ValueTask.FromException(exception));

        var handler = CreateHandler(processor);

        var actualException = await Assert.ThrowsAsync<InvalidOperationException>(
            () => handler.HandleAsync(
                channel.Object,
                delivery,
                CancellationToken.None));

        Assert.Same(exception, actualException);
        channel.Verify(
            mock => mock.BasicNackAsync(
                delivery.DeliveryTag,
                false,
                false,
                CancellationToken.None),
            Times.Once);
        channel.Verify(
            mock => mock.BasicAckAsync(
                It.IsAny<ulong>(),
                It.IsAny<bool>(),
                It.IsAny<CancellationToken>()),
            Times.Never);
        processor.Verify(
            service => service.ProcessAsync(
                It.IsAny<IncidentCreatedEvent>(),
                It.IsAny<CancellationToken>()),
            Times.Never);
    }

    private static Mock<IChannel> CreateChannelMock()
    {
        var channel = new Mock<IChannel>();
        channel
            .Setup(mock => mock.BasicAckAsync(
                It.IsAny<ulong>(),
                It.IsAny<bool>(),
                It.IsAny<CancellationToken>()))
            .Returns(ValueTask.CompletedTask);
        channel
            .Setup(mock => mock.BasicNackAsync(
                It.IsAny<ulong>(),
                It.IsAny<bool>(),
                It.IsAny<bool>(),
                It.IsAny<CancellationToken>()))
            .Returns(ValueTask.CompletedTask);
        return channel;
    }

    private static Mock<IIncidentProcessor> CreateProcessorMock()
    {
        var processor = new Mock<IIncidentProcessor>();
        processor
            .Setup(service => service.ProcessAsync(
                It.IsAny<IncidentCreatedEvent>(),
                It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        return processor;
    }

    private static IncidentMessageHandler CreateHandler(
        Mock<IIncidentProcessor> processor)
    {
        var retryPolicy = new IncidentProcessingRetryPolicy(
            Options.Create(new ProcessingRetryOptions
            {
                MaxAttempts = 3,
                InitialDelay = TimeSpan.Zero,
                MaxDelay = TimeSpan.Zero
            }),
            NullLogger<IncidentProcessingRetryPolicy>.Instance);

        return new IncidentMessageHandler(
            processor.Object,
            retryPolicy,
            NullLogger<IncidentMessageHandler>.Instance);
    }

    private static BasicDeliverEventArgs CreateDelivery(byte[] body)
    {
        return new BasicDeliverEventArgs(
            "test-consumer",
            42,
            redelivered: false,
            exchange: string.Empty,
            routingKey: string.Empty,
            new BasicProperties(),
            body);
    }

    private static IncidentCreatedEvent CreateIncidentEvent()
    {
        return new IncidentCreatedEvent(
            Guid.NewGuid(),
            "AzureAppService",
            "Critical",
            "Database connection timeout",
            DateTimeOffset.UtcNow);
    }

    private static byte[] Serialize(IncidentCreatedEvent incidentEvent)
    {
        return JsonSerializer.SerializeToUtf8Bytes(
            incidentEvent,
            JsonSerializerOptions.Web);
    }

    private static void VerifyNoAcknowledgement(Mock<IChannel> channel)
    {
        channel.Verify(
            mock => mock.BasicAckAsync(
                It.IsAny<ulong>(),
                It.IsAny<bool>(),
                It.IsAny<CancellationToken>()),
            Times.Never);
        channel.Verify(
            mock => mock.BasicNackAsync(
                It.IsAny<ulong>(),
                It.IsAny<bool>(),
                It.IsAny<bool>(),
                It.IsAny<CancellationToken>()),
            Times.Never);
    }
}
