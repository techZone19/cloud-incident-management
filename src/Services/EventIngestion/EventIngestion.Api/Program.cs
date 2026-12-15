using EventIngestion.Api.Configuration;
using EventIngestion.Api.Contracts;
using EventIngestion.Api.Messaging;
using EventIngestion.Api.Services;
using Microsoft.Extensions.Options;
using RabbitMQ.Client;
using Serilog;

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
builder.Services.AddSingleton<IRabbitMqConnectionProvider, RabbitMqConnectionProvider>();
builder.Services.AddSingleton<IRabbitMqChannelProvider, RabbitMqChannelProvider>();
builder.Services.AddSingleton<IEventPublisher, RabbitMqPublisher>();
builder.Services.AddSingleton<IConnectionFactory>(serviceProvider =>
{
    var settings = serviceProvider
        .GetRequiredService<IOptions<RabbitMqOptions>>()
        .Value;

    return new ConnectionFactory
    {
        HostName = settings.HostName,
        Port = settings.Port,
        VirtualHost = settings.VirtualHost,
        UserName = settings.UserName,
        Password = settings.Password,

        AutomaticRecoveryEnabled = true,
        TopologyRecoveryEnabled = true,

        NetworkRecoveryInterval = TimeSpan.FromSeconds(5)
    };
});

builder.Services.AddHealthChecks();
builder.Services.AddOptions<RabbitMqOptions>()
.BindConfiguration(RabbitMqOptions.SectionName)
.Validate(option => !string.IsNullOrWhiteSpace(option.HostName), "RabbitMQ HostName is required.")
.Validate(option => option.Port is > 0 and < 65536, "RabbitMQ Port must be a valid port number.")
.Validate(option => !string.IsNullOrWhiteSpace(option.ExchangeName), "RabbitMQ ExchangeName is required.")
.Validate(option => !string.IsNullOrWhiteSpace(option.QueueName), "RabbitMQ QueueName is required.")
.Validate(option => !string.IsNullOrWhiteSpace(option.RoutingKey), "RabbitMQ RoutingKey is required.")
.Validate(options =>
    !string.IsNullOrWhiteSpace(options.UserName),
    "RabbitMQ username is required.")
.Validate(options =>
    !string.IsNullOrWhiteSpace(options.Password),
    "RabbitMQ password is required.")
.ValidateOnStart();

var app = builder.Build();

app.UseSerilogRequestLogging();


// Configure the HTTP request pipeline.
if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

app.UseHttpsRedirection();

app.MapHealthChecks("/health");
app.MapPost("/api/events", (EventRequest request, IEventIngestionService eventService) =>
{
    if (string.IsNullOrWhiteSpace(request.Source) ||
       string.IsNullOrWhiteSpace(request.Message))
    {
        return Results.BadRequest("Source and Message are required.");
    }

    var eventId = eventService.ReceiveEvent(
        request.Source,
        request.Severity,
        request.Message);

    return Results.Accepted(
        value: new
        {
            EventId = eventId,
            Status = "Received",
            request.Source,
            request.Severity,
            request.Message
        });

});


await app.RunAsync();
