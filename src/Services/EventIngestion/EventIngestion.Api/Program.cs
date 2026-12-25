using CloudIncidentManagement.Messaging.DependencyInjection;
using EventIngestion.Api.Endpoints;
using EventIngestion.Api.Messaging;
using EventIngestion.Api.Services;
using Serilog;

var builder = WebApplication.CreateBuilder(args);

builder.Host.UseSerilog((context, services, configuration) =>
{
    configuration
        .ReadFrom.Configuration(context.Configuration)
        .ReadFrom.Services(services);
});

builder.Services.AddOpenApi();

builder.Services.AddScoped<IEventIngestionService, EventIngestionService>();
builder.Services.AddScoped<IEventPublisher, MassTransitEventPublisher>();

builder.Services.AddHealthChecks();

builder.Services.AddMessagingTransport(builder.Configuration);

var app = builder.Build();

app.UseSerilogRequestLogging();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

app.UseHttpsRedirection();

app.MapHealthChecks("/health");
app.MapEventEndpoints();

await app.RunAsync();
