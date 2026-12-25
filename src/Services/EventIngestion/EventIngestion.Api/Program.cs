using EventIngestion.Api.Configuration;
using EventIngestion.Api.Endpoints;
using EventIngestion.Api.Messaging;
using EventIngestion.Api.Services;
using MassTransit;
using Microsoft.Extensions.Options;
using Serilog;
using CloudIncidentManagement.Contracts.Events;
using Azure.Messaging.ServiceBus;
using Azure.Messaging.ServiceBus.Administration;

var builder = WebApplication.CreateBuilder(args);

builder.Host.UseSerilog((context, services, configuration) =>
{
    configuration
    .ReadFrom.Configuration(context.Configuration)
    .ReadFrom.Services(services);
});

// Add services to the container.
// Learn more about configuring OpenAPI at https://aka.ms/aspnet/openapi
builder.Services.AddOpenApi();
builder.Services.AddScoped<IEventIngestionService, EventIngestionService>();
builder.Services.AddScoped<IEventPublisher, MassTransitEventPublisher>();
builder.Services.AddHealthChecks();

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

builder.Services.AddMassTransit(x =>
{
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
        });
    }
});

var app = builder.Build();

app.UseSerilogRequestLogging();


// Configure the HTTP request pipeline.
if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

app.UseHttpsRedirection();

app.MapHealthChecks("/health");
app.MapEventEndpoints();

await app.RunAsync();
