using CloudIncidentManagement.Contracts.Events;
using IncidentProcessing.Worker.Configuration;
using IncidentProcessing.Worker.Messaging;
using IncidentProcessing.Worker.Persistence;
using IncidentProcessing.Worker.Processing;
using MassTransit;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Azure.Messaging.ServiceBus;
using Azure.Messaging.ServiceBus.Administration;

var builder = Host.CreateApplicationBuilder(args);

var incidentConnectionString =
    builder.Configuration.GetConnectionString("IncidentDatabase");
if (string.IsNullOrWhiteSpace(incidentConnectionString))
{
    throw new InvalidOperationException(
        "Connection string 'IncidentDatabase' is required.");
}

builder.Services.AddDbContextFactory<IncidentDbContext>(
    options => options.UseSqlServer(incidentConnectionString));
builder.Services.AddOptions<MessagingOptions>()
    .BindConfiguration(MessagingOptions.SectionName)
    .Validate(
        options =>
            string.Equals(
                options.Transport?.Trim(),
                MessagingOptions.RabbitMq,
                StringComparison.OrdinalIgnoreCase) ||
            string.Equals(
                options.Transport?.Trim(),
                MessagingOptions.AzureServiceBus,
                StringComparison.OrdinalIgnoreCase),
        "Messaging:Transport must be either RabbitMQ or AzureServiceBus.")
    .ValidateOnStart();

var transport = (
    builder.Configuration[$"{MessagingOptions.SectionName}:Transport"]
    ?? MessagingOptions.RabbitMq).Trim();

var useRabbitMq = string.Equals(
    transport,
    MessagingOptions.RabbitMq,
    StringComparison.OrdinalIgnoreCase);

var useAzureServiceBus = string.Equals(
    transport,
    MessagingOptions.AzureServiceBus,
    StringComparison.OrdinalIgnoreCase);

if (!useRabbitMq && !useAzureServiceBus)
{
    throw new InvalidOperationException(
        $"Unsupported messaging transport: {transport}");
}

if (useRabbitMq)
{
    builder.Services.AddOptions<RabbitMqOptions>()
        .BindConfiguration(RabbitMqOptions.SectionName)
        .Validate(
            options => !string.IsNullOrWhiteSpace(options.HostName),
            "RabbitMQ HostName is required.")
        .Validate(
            options => options.Port is > 0 and < 65536,
            "RabbitMQ Port must be valid.")
        .Validate(
            options => !string.IsNullOrWhiteSpace(options.VirtualHost),
            "RabbitMQ VirtualHost is required.")
        .Validate(
            options => !string.IsNullOrWhiteSpace(options.UserName),
            "RabbitMQ username is required.")
        .Validate(
            options => !string.IsNullOrWhiteSpace(options.Password),
            "RabbitMQ password is required.")
        .Validate(
            options => !string.IsNullOrWhiteSpace(options.QueueName),
            "RabbitMQ QueueName is required.")
        .Validate(
            options => options.PrefetchCount > 0,
            "RabbitMQ PrefetchCount must be greater than zero.")
        .ValidateOnStart();
}
else
{
    builder.Services.AddOptions<AzureServiceBusOptions>()
        .BindConfiguration(AzureServiceBusOptions.SectionName)
        .Validate(
            options =>
                options.UseEmulator
                    ? !string.IsNullOrWhiteSpace(options.ConnectionString) &&
                      !string.IsNullOrWhiteSpace(options.AdministrationConnectionString) &&
                      !string.IsNullOrWhiteSpace(options.EmulatorHost)
                    : !string.IsNullOrWhiteSpace(options.ConnectionString) ||
                      !string.IsNullOrWhiteSpace(options.FullyQualifiedNamespace),
            "Azure Service Bus configuration is incomplete.")
        .ValidateOnStart();
}

var useAzureServiceBusEmulator =
    useAzureServiceBus &&
    builder.Configuration.GetValue<bool>(
        $"{AzureServiceBusOptions.SectionName}:UseEmulator");

if (useAzureServiceBusEmulator)
{
    builder.Services.AddSingleton<ServiceBusClient>(serviceProvider =>
    {
        var settings = serviceProvider
            .GetRequiredService<IOptions<AzureServiceBusOptions>>()
            .Value;

        return new ServiceBusClient(settings.ConnectionString);
    });

    builder.Services.AddSingleton<ServiceBusAdministrationClient>(
        serviceProvider =>
        {
            var settings = serviceProvider
                .GetRequiredService<IOptions<AzureServiceBusOptions>>()
                .Value;

            return new ServiceBusAdministrationClient(
                settings.AdministrationConnectionString);
        });
}

// SQL incident processing
builder.Services.AddScoped<IIncidentProcessor, SqlIncidentProcessor>();

builder.Services.AddMassTransit(x =>
{
    x.AddConsumer<IncidentCreatedConsumer>();

    if (useRabbitMq)
    {
        x.UsingRabbitMq((context, cfg) =>
        {
            var settings = context
                .GetRequiredService<IOptions<RabbitMqOptions>>()
                .Value;

            cfg.Host(
                settings.HostName,
                (ushort)settings.Port,
                settings.VirtualHost,
                host =>
                {
                    host.Username(settings.UserName);
                    host.Password(settings.Password);
                });

            cfg.ReceiveEndpoint(settings.QueueName, endpoint =>
            {
                endpoint.SetQuorumQueue();

                endpoint.PrefetchCount = settings.PrefetchCount;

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

                endpoint.ConfigureConsumer<IncidentCreatedConsumer>(context);
            });
        });
    }
    else
    {
        x.UsingAzureServiceBus((context, cfg) =>
        {
            var settings = context
                .GetRequiredService<IOptions<AzureServiceBusOptions>>()
                .Value;

            if (settings.UseEmulator)
            {
                var serviceBusClient =
                    context.GetRequiredService<ServiceBusClient>();

                var administrationClient =
                    context.GetRequiredService<ServiceBusAdministrationClient>();

                cfg.Host(
                    new Uri($"sb://{settings.EmulatorHost}"),
                    serviceBusClient,
                    administrationClient);
            }
            else if (!string.IsNullOrWhiteSpace(settings.ConnectionString))
            {
                cfg.Host(settings.ConnectionString);
            }
            else
            {
                cfg.Host(
                    new Uri($"sb://{settings.FullyQualifiedNamespace}"));
            }

            cfg.Message<IncidentCreatedEvent>(
                message => message.SetEntityName("incident-created"));

            cfg.SubscriptionEndpoint<IncidentCreatedEvent>(
                settings.SubscriptionName,
                endpoint =>
                {
                    endpoint.PrefetchCount = settings.PrefetchCount;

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

                    endpoint.ConfigureConsumer<IncidentCreatedConsumer>(context);
                });
        });
    }
});

var host = builder.Build();
await host.RunAsync();
