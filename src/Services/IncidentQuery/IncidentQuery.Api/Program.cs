using IncidentQuery.Api.Data;
using IncidentQuery.Api.Endpoints;
using IncidentQuery.Api.Services;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

var connectionString =
    builder.Configuration.GetConnectionString("IncidentReadDatabase");

if (string.IsNullOrWhiteSpace(connectionString))
{
    throw new InvalidOperationException(
        "Connection string 'IncidentReadDatabase' is required.");
}

builder.Services.AddDbContext<IncidentReadDbContext>(
    options => options.UseSqlServer(connectionString));

builder.Services.AddScoped<
    IIncidentQueryService,
    IncidentQueryService>();

var app = builder.Build();

app.MapGet("/", () => Results.Ok(new
{
    Service = "Incident Query API",
    Status = "Running"
}));

app.MapIncidentEndpoints();

await app.RunAsync();
