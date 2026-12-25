
using Azure.Messaging.ServiceBus;
using Azure.Messaging.ServiceBus.Administration;
using CloudIncidentManagement.Contracts.Events;
using EventIngestion.Api.Messaging;
using IncidentProcessing.Worker.Messaging;
using IncidentProcessing.Worker.Processing;
using MassTransit;
using Messaging.Transport.IntegrationTests.Configuration;
using Messaging.Transport.IntegrationTests.Fakes;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Xunit;

namespace Messaging.Transport.IntegrationTests.AzureServiceBus;

[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class AzureServiceBusTransportCollection
    : ICollectionFixture<AzureServiceBusTransportFixture>
{
    public const string Name = "Azure Service Bus transport";
}

public sealed class AzureServiceBusTransportFixture : IAsyncLifetime
{
    private AzureServiceBusTestSettings _settings = null!;
    private IHost? _consumerHost;
    private IHost? _publisherHost;
    private IServiceScope? _publisherScope;

    public IEventPublisher Publisher { get; private set; } = null!;

    internal RecordingIncidentProcessor Processor { get; private set; } = null!;

    public async Task InitializeAsync()
    {
        _settings = AzureServiceBusTestSettings.Load();
        Processor = new RecordingIncidentProcessor();

        // Start the consumer before the publisher.
        _consumerHost = CreateConsumerHost();
        await _consumerHost.StartAsync();

        _publisherHost = CreatePublisherHost();
        await _publisherHost.StartAsync();

        _publisherScope = _publisherHost.Services.CreateScope();
        Publisher = _publisherScope.ServiceProvider
            .GetRequiredService<IEventPublisher>();
    }

    private IHost CreateConsumerHost()
    {
        var builder = Host.CreateApplicationBuilder();

        builder.Services.AddSingleton<IIncidentProcessor>(Processor);

        builder.Services.AddMassTransit(x =>
        {
            x.AddConsumer<IncidentCreatedConsumer>();

            x.UsingAzureServiceBus((context, cfg) =>
            {
                cfg.Host(
                    new Uri($"sb://{_settings.EmulatorHost}"),
                    new ServiceBusClient(_settings.ConnectionString),
                    new ServiceBusAdministrationClient(
                        _settings.AdministrationConnectionString));

                cfg.Message<IncidentCreatedEvent>(
                    message => message.SetEntityName(_settings.TopicName));

                cfg.SubscriptionEndpoint<IncidentCreatedEvent>(
                    _settings.SubscriptionPrefix,
                    endpoint =>
                    {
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

    private IHost CreatePublisherHost()
    {
        var builder = Host.CreateApplicationBuilder();

        builder.Services.AddMassTransit(x =>
        {
            x.UsingAzureServiceBus((context, cfg) =>
            {
                cfg.Host(
                    new Uri($"sb://{_settings.EmulatorHost}"),
                    new ServiceBusClient(_settings.ConnectionString),
                    new ServiceBusAdministrationClient(
                        _settings.AdministrationConnectionString));

                cfg.Message<IncidentCreatedEvent>(
                    message => message.SetEntityName(_settings.TopicName));
            });
        });

        builder.Services.AddScoped<IEventPublisher, MassTransitEventPublisher>();

        return builder.Build();
    }

    public async Task DisposeAsync()
    {
        _publisherScope?.Dispose();

        if (_publisherHost is not null)
        {
            await _publisherHost.StopAsync();
            _publisherHost.Dispose();
        }

        if (_consumerHost is not null)
        {
            await _consumerHost.StopAsync();
            _consumerHost.Dispose();
        }
    }
}
