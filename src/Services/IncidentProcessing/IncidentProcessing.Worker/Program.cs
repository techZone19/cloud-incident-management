using IncidentProcessing.Worker;
using IncidentProcessing.Worker.Configuration;
using IncidentProcessing.Worker.Messaging;
using IncidentProcessing.Worker.Persistence;
using IncidentProcessing.Worker.Processing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using RabbitMQ.Client;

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

builder.Services.AddOptions<RabbitMqOptions>()
    .BindConfiguration(RabbitMqOptions.SectionName)
    .Validate(
        options => !string.IsNullOrWhiteSpace(options.HostName),
        "RabbitMQ HostName is required.")
    .Validate(
        options => options.Port is > 0 and < 65536,
        "RabbitMQ Port must be a valid port number.")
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
    .Validate(
        options => options.ProcessingDrainTimeout >= TimeSpan.Zero &&
                   options.ProcessingDrainTimeout <= TimeSpan.FromMinutes(5),
        "RabbitMQ ProcessingDrainTimeout must be between zero and five minutes.")
    .ValidateOnStart();

builder.Services.AddOptions<ProcessingRetryOptions>()
    .BindConfiguration("ProcessingRetry")
    .Validate(
        options => options.MaxAttempts >= 1,
        "Processing retry MaxAttempts must be at least one.")
    .Validate(
        options => options.InitialDelay >= TimeSpan.Zero,
        "Processing retry InitialDelay cannot be negative.")
    .Validate(
        options => options.MaxDelay >= options.InitialDelay &&
                   options.MaxDelay >= TimeSpan.Zero,
        "Processing retry MaxDelay must be non-negative and at least InitialDelay.")
    .ValidateOnStart();

builder.Services.AddOptions<RabbitMqSupervisorOptions>()
    .BindConfiguration("RabbitMqSupervisor")
    .Validate(
        options => options.InitialDelay > TimeSpan.Zero,
        "RabbitMQ supervisor InitialDelay must be positive.")
    .Validate(
        options => options.MaxDelay >= options.InitialDelay &&
                   options.MaxDelay <= TimeSpan.FromSeconds(30),
        "RabbitMQ supervisor MaxDelay must be at least InitialDelay and no more than 30 seconds.")
    .ValidateOnStart();

builder.Services.AddSingleton<IConnectionFactory>(serviceProvider =>
{
    var options = serviceProvider
        .GetRequiredService<IOptions<RabbitMqOptions>>()
        .Value;

    return new ConnectionFactory
    {
        HostName = options.HostName,
        Port = options.Port,
        VirtualHost = options.VirtualHost,
        UserName = options.UserName,
        Password = options.Password,
        AutomaticRecoveryEnabled = false,
        TopologyRecoveryEnabled = false,
        ConsumerDispatchConcurrency = 1
    };
});

builder.Services.AddSingleton<
    IRabbitMqConnectionProvider,
    RabbitMqConnectionProvider>();

builder.Services.AddSingleton<RabbitMqConsumer>();
builder.Services.AddSingleton<RabbitMqConsumerSupervisor>();
builder.Services.AddSingleton<IncidentProcessingRetryPolicy>();

// SQL incident processing
builder.Services.AddScoped<IIncidentProcessor, SqlIncidentProcessor>();
builder.Services.AddScoped<IncidentMessageHandler>();

// Activate RabbitMQ message processing
builder.Services.AddHostedService<Worker>();

var host = builder.Build();
await host.RunAsync();
