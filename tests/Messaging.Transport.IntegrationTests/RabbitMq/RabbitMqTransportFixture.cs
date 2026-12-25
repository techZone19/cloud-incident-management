
using System.Net.Sockets;
using EventIngestion.Api.Messaging;
using IncidentProcessing.Worker.Messaging;
using IncidentProcessing.Worker.Processing;
using MassTransit;
using Messaging.Transport.IntegrationTests.Configuration;
using Messaging.Transport.IntegrationTests.Fakes;
using Messaging.Transport.IntegrationTests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Xunit;

namespace Messaging.Transport.IntegrationTests.RabbitMq;

[CollectionDefinition("RabbitMQ transport", DisableParallelization = true)]
public sealed class RabbitMqTransportCollection
    : ICollectionFixture<RabbitMqTransportFixture>
{
    public const string Name = "RabbitMQ transport";
}

public sealed class RabbitMqTransportFixture : IAsyncLifetime
{
    private const string QueueName = "incidents.queue";
    private const ushort PrefetchCount = 10;

    private IHost? _consumerHost;
    private IHost? _publisherHost;
    private IServiceScope? _publisherScope;

    private bool _consumerStarted;
    private bool _publisherStarted;

    public IEventPublisher Publisher { get; private set; } = null!;

    internal RecordingIncidentProcessor Processor { get; private set; } = null!;

    public async Task InitializeAsync()
    {
        var settings = RabbitMqTestSettings.Load();

        Processor = new RecordingIncidentProcessor();

        using var startupTimeout =
            new CancellationTokenSource(
                MessagingTestTimeouts.BrokerReadiness);

        await WaitForBrokerAsync(settings, startupTimeout.Token);

        try
        {
            // Start the consumer first so its queue and binding are ready.
            _consumerHost = CreateConsumerHost(settings, Processor);

            await _consumerHost.StartAsync(startupTimeout.Token);
            _consumerStarted = true;

            // Start the actual production publisher implementation.
            _publisherHost = CreatePublisherHost(settings);

            await _publisherHost.StartAsync(startupTimeout.Token);
            _publisherStarted = true;

            _publisherScope = _publisherHost.Services.CreateScope();

            Publisher = _publisherScope.ServiceProvider
                .GetRequiredService<IEventPublisher>();
        }
        catch
        {
            try
            {
                await DisposeAsync();
            }
            catch
            {
                // Preserve the original startup exception.
            }

            throw;
        }
    }

    public async Task DisposeAsync()
    {
        _publisherScope?.Dispose();
        _publisherScope = null;

        var publisherHost = _publisherHost;
        var consumerHost = _consumerHost;

        _publisherHost = null;
        _consumerHost = null;

        try
        {
            await StopHostAsync(publisherHost, _publisherStarted);
        }
        finally
        {
            await StopHostAsync(consumerHost, _consumerStarted);
        }
    }

    private static IHost CreatePublisherHost(
        RabbitMqTestSettings settings)
    {
        var builder = Host.CreateApplicationBuilder();

        builder.Logging.SetMinimumLevel(LogLevel.Warning);

        builder.Services.AddScoped<
            IEventPublisher,
            MassTransitEventPublisher>();

        builder.Services.AddMassTransit(x =>
        {
            x.UsingRabbitMq((_, cfg) =>
            {
                cfg.Host(
                    settings.HostName,
                    (ushort)settings.Port,
                    settings.VirtualHost,
                    host =>
                    {
                        host.Username(settings.Publisher.UserName);
                        host.Password(settings.Publisher.Password);
                    });
            });
        });

        return builder.Build();
    }

    private static IHost CreateConsumerHost(
        RabbitMqTestSettings settings,
        RecordingIncidentProcessor processor)
    {
        var builder = Host.CreateApplicationBuilder();

        builder.Logging.SetMinimumLevel(LogLevel.Warning);

        builder.Services.AddScoped<IIncidentProcessor>(_ => processor);

        builder.Services.AddMassTransit(x =>
        {
            x.AddConsumer<IncidentCreatedConsumer>();

            x.UsingRabbitMq((context, cfg) =>
            {
                cfg.Host(
                    settings.HostName,
                    (ushort)settings.Port,
                    settings.VirtualHost,
                    host =>
                    {
                        host.Username(settings.Consumer.UserName);
                        host.Password(settings.Consumer.Password);
                    });

                cfg.ReceiveEndpoint(QueueName, endpoint =>
                {
                    endpoint.SetQuorumQueue();

                    endpoint.PrefetchCount = PrefetchCount;

                    endpoint.UseCircuitBreaker(cb =>
                    {
                        cb.TrackingPeriod = TimeSpan.FromMinutes(1);
                        cb.TripThreshold = 15;
                        cb.ActiveThreshold = 10;
                        cb.ResetInterval = TimeSpan.FromMinutes(5);

                        cb.Handle<TransientIncidentProcessingException>();
                    });

                    endpoint.UseMessageRetry(retry =>
                    {
                        retry.Handle<TransientIncidentProcessingException>();

                        retry.Intervals(
                            TimeSpan.FromSeconds(1),
                            TimeSpan.FromSeconds(2));
                    });

                    endpoint.ConfigureConsumer<IncidentCreatedConsumer>(
                        context);
                });
            });
        });

        return builder.Build();
    }

    private static async Task WaitForBrokerAsync(
        RabbitMqTestSettings settings,
        CancellationToken cancellationToken)
    {
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();

            try
            {
                using var client = new TcpClient();

                await client.ConnectAsync(
                    settings.HostName,
                    settings.Port,
                    cancellationToken);

                return;
            }
            catch (SocketException)
            {
                await Task.Delay(
                    TimeSpan.FromMilliseconds(250),
                    cancellationToken);
            }
        }
    }

    private static async Task StopHostAsync(
        IHost? host,
        bool started)
    {
        if (host is null)
        {
            return;
        }

        try
        {
            if (started)
            {
                using var timeout =
                    new CancellationTokenSource(
                        TimeSpan.FromSeconds(10));

                await host.StopAsync(timeout.Token);
            }
        }
        finally
        {
            host.Dispose();
        }
    }
}
