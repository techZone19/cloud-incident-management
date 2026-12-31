
using CloudIncidentManagement.Contracts.Events;
using CloudIncidentManagement.Messaging.Configuration;
using CloudIncidentManagement.Messaging.DependencyInjection;
using IncidentProcessing.Worker.Configuration;
using IncidentProcessing.Worker.Messaging;
using IncidentProcessing.Worker.Persistence;
using IncidentProcessing.Worker.Processing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using IncidentProcessing.Worker.HealthChecks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.Http;
using Serilog;
using MassTransit.Logging;
using CloudIncidentManagement.Configuration.KeyVault;

var builder = WebApplication.CreateBuilder(args);

builder.Host.UseSerilog((context, services, configuration) =>
{
    configuration
        .ReadFrom.Configuration(context.Configuration)
        .ReadFrom.Services(services);
});

await KeyVaultConnectionStringLoader.LoadAsync(
    builder.Configuration,
    "incident-worker-sql-connection-string",
    "IncidentDatabase");

var incidentConnectionString =
    builder.Configuration.GetConnectionString("IncidentDatabase");

if (string.IsNullOrWhiteSpace(incidentConnectionString))
{
    throw new InvalidOperationException(
        "Connection string 'IncidentDatabase' is required.");
}

builder.Services.AddDbContextFactory<IncidentDbContext>(
    options => options.UseSqlServer(incidentConnectionString));

if (args.Contains("--migrate", StringComparer.OrdinalIgnoreCase))
{
    await using var migrationHost = builder.Build();

    await using var scope = migrationHost.Services.CreateAsyncScope();

    var dbContextFactory = scope.ServiceProvider
        .GetRequiredService<IDbContextFactory<IncidentDbContext>>();

    await using var dbContext =
        await dbContextFactory.CreateDbContextAsync();

    Log.Information("Applying pending Incident database migrations.");

    await dbContext.Database.MigrateAsync();

    Log.Information("Incident database migrations completed successfully.");

    return;
}

builder.Services.AddScoped<IIncidentProcessor, SqlIncidentProcessor>();

var transport = MessagingTransportResolver.Resolve(
    builder.Configuration);

if (transport == MessagingTransport.RabbitMq)
{
    builder.Services.AddOptions<RabbitMqEndpointOptions>()
        .BindConfiguration(RabbitMqEndpointOptions.SectionName)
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
    builder.Services.AddOptions<AzureServiceBusEndpointOptions>()
        .BindConfiguration(AzureServiceBusEndpointOptions.SectionName)
        .Validate(
            options => !string.IsNullOrWhiteSpace(options.SubscriptionName),
            "Azure Service Bus SubscriptionName is required.")
        .Validate(
            options => options.PrefetchCount > 0,
            "Azure Service Bus PrefetchCount must be greater than zero.")
        .ValidateOnStart();
}

builder.Services.AddMessagingTransport(
    builder.Configuration,

    configureBus: registration =>
    {
        registration.AddConsumer<IncidentCreatedConsumer>();
    },

    configureRabbitMq: (context, cfg) =>
    {
        var settings = context
            .GetRequiredService<IOptions<RabbitMqEndpointOptions>>()
            .Value;

        cfg.ReceiveEndpoint(settings.QueueName, endpoint =>
        {
            endpoint.SetQuorumQueue();

            endpoint.ConfigureIncidentProcessing(
                context,
                settings.PrefetchCount);
        });
    },

    configureAzureServiceBus: (context, cfg) =>
    {
        var settings = context
            .GetRequiredService<IOptions<AzureServiceBusEndpointOptions>>()
            .Value;

        cfg.SubscriptionEndpoint<IncidentCreatedEvent>(
            settings.SubscriptionName,
            endpoint =>
            {
                endpoint.ConfigureIncidentProcessing(
                    context,
                    settings.PrefetchCount);
            });
    });

builder.Services.AddOpenTelemetry()
    .WithTracing(tracing => tracing
        .AddSource("Microsoft.AspNetCore")
        .AddSource(DiagnosticHeaders.DefaultListenerName));

builder.Services.AddHealthChecks()
    .AddCheck<SqlServerHealthCheck>(
        "sql-server",
        tags: ["ready"]);

var app = builder.Build();

app.MapHealthChecks("/health/live", new HealthCheckOptions
{
    Predicate = _ => false
});

app.MapHealthChecks("/health/ready", new HealthCheckOptions
{
    Predicate = check => check.Tags.Contains("ready"),
    ResultStatusCodes =
    {
        [HealthStatus.Healthy] = StatusCodes.Status200OK,
        [HealthStatus.Degraded] = StatusCodes.Status503ServiceUnavailable,
        [HealthStatus.Unhealthy] = StatusCodes.Status503ServiceUnavailable
    }
});

try
{
    await app.RunAsync();
}
finally
{
    await Log.CloseAndFlushAsync();
}
