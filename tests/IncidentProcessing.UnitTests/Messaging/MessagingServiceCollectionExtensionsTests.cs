
using Azure.Messaging.ServiceBus;
using Azure.Messaging.ServiceBus.Administration;
using CloudIncidentManagement.Messaging.Configuration;
using CloudIncidentManagement.Messaging.DependencyInjection;
using MassTransit;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using System.Security.Cryptography;

namespace IncidentProcessing.UnitTests.Messaging;

public sealed class MessagingServiceCollectionExtensionsTests
{

    [Fact]
    public async Task AddMessagingTransport_WithRabbitMq_RegistersBus()
    {
        var configuration = CreateConfiguration(
            ("Messaging:Transport", "RabbitMQ"),
            ("RabbitMQ:HostName", "localhost"),
            ("RabbitMQ:Port", "5672"),
            ("RabbitMQ:VirtualHost", "/"),
            ("RabbitMQ:UserName", $"unit-test-{Guid.NewGuid():N}"),
            ("RabbitMQ:Password", Guid.NewGuid().ToString("N")));

        var services = CreateServices(configuration);
        var busConfigured = false;
        var rabbitMqConfigured = false;

        services.AddMessagingTransport(
            configuration,
            configureBus: _ => busConfigured = true,
            configureRabbitMq: (_, _) => rabbitMqConfigured = true);

        await using var provider = services.BuildServiceProvider();

        var bus = provider.GetRequiredService<IBusControl>();
        var options = provider.GetRequiredService<IOptions<RabbitMqOptions>>().Value;

        Assert.NotNull(bus);
        Assert.True(busConfigured);
        Assert.True(rabbitMqConfigured);
        Assert.Equal("localhost", options.HostName);
    }

    [Fact]
    public async Task AddMessagingTransport_WithAzureConnectionString_RegistersBus()
    {
        var configuration = CreateConfiguration(
            ("Messaging:Transport", "AzureServiceBus"),
           ("AzureServiceBus:ConnectionString",
             CreateServiceBusConnectionString(
             "example.servicebus.windows.net")));

        var services = CreateServices(configuration);
        var azureConfigured = false;

        services.AddMessagingTransport(
            configuration,
            configureAzureServiceBus: (_, _) => azureConfigured = true);

        await using var provider = services.BuildServiceProvider();

        var bus = provider.GetRequiredService<IBusControl>();

        Assert.NotNull(bus);
        Assert.True(azureConfigured);
    }

    [Fact]
    public async Task AddMessagingTransport_WithAzureNamespace_RegistersBus()
    {
        var configuration = CreateConfiguration(
            ("Messaging:Transport", "AzureServiceBus"),
            ("AzureServiceBus:FullyQualifiedNamespace",
                "example.servicebus.windows.net"));

        var services = CreateServices(configuration);

        services.AddMessagingTransport(configuration);

        await using var provider = services.BuildServiceProvider();

        Assert.NotNull(provider.GetRequiredService<IBusControl>());
    }

    [Fact]
    public async Task AddMessagingTransport_WithEmulator_RegistersClients()
    {
        var emulatorConnectionString = CreateServiceBusConnectionString("127.0.0.2");
        var configuration = CreateConfiguration(
            ("Messaging:Transport", "AzureServiceBus"),
            ("AzureServiceBus:UseEmulator", "true"),
            ("AzureServiceBus:ConnectionString", emulatorConnectionString),
            ("AzureServiceBus:AdministrationConnectionString", emulatorConnectionString),
            ("AzureServiceBus:EmulatorHost", "127.0.0.2"));

        var services = CreateServices(configuration);

        services.AddMessagingTransport(configuration);

        await using var provider = services.BuildServiceProvider();

        Assert.NotNull(provider.GetRequiredService<ServiceBusClient>());
        Assert.NotNull(provider.GetRequiredService<ServiceBusAdministrationClient>());
        Assert.NotNull(provider.GetRequiredService<IBusControl>());
    }

    [Fact]
    public void AddMessagingTransport_WithInvalidRabbitMqOptions_ThrowsValidationException()
    {
        var configuration = CreateConfiguration(
            ("Messaging:Transport", "RabbitMQ"));

        var services = CreateServices(configuration);
        services.AddMessagingTransport(configuration);

        using var provider = services.BuildServiceProvider();

        Assert.Throws<OptionsValidationException>(
            () => provider.GetRequiredService<IOptions<RabbitMqOptions>>().Value);
    }

    [Fact]
    public void AddMessagingTransport_WithInvalidAzureOptions_ThrowsValidationException()
    {
        var configuration = CreateConfiguration(
            ("Messaging:Transport", "AzureServiceBus"));

        var services = CreateServices(configuration);
        services.AddMessagingTransport(configuration);

        using var provider = services.BuildServiceProvider();

        Assert.Throws<OptionsValidationException>(
            () => provider.GetRequiredService<IOptions<AzureServiceBusOptions>>().Value);
    }

    [Theory]
    [InlineData(null, MessagingTransport.RabbitMq)]
    [InlineData("", MessagingTransport.RabbitMq)]
    [InlineData("rabbitmq", MessagingTransport.RabbitMq)]
    [InlineData(" AZURESERVICEBUS ", MessagingTransport.AzureServiceBus)]
    public void Resolve_ReturnsExpectedTransport(
        string? transport,
        MessagingTransport expected)
    {
        var configuration = CreateConfiguration(
            ("Messaging:Transport", transport));

        Assert.Equal(expected, MessagingTransportResolver.Resolve(configuration));
    }

    [Theory]
    [InlineData(null, true)]
    [InlineData("", true)]
    [InlineData("RabbitMQ", true)]
    [InlineData("AzureServiceBus", true)]
    [InlineData("Kafka", false)]
    public void IsSupported_ReturnsExpectedResult(
        string? transport,
        bool expected)
    {
        Assert.Equal(expected, MessagingTransportResolver.IsSupported(transport));
    }

    private static string CreateServiceBusConnectionString(string host)
    {
        var key = Convert.ToBase64String(
            RandomNumberGenerator.GetBytes(32));

        return $"Endpoint=sb://{host}/;" +
               $"SharedAccessKeyName=UnitTest;" +
               $"SharedAccessKey={key}";
    }

    private static ServiceCollection CreateServices(IConfiguration configuration)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IConfiguration>(configuration);

        return services;
    }

    private static IConfiguration CreateConfiguration(
        params (string Key, string? Value)[] values)
    {
        return new ConfigurationBuilder()
            .AddInMemoryCollection(
                values.ToDictionary(x => x.Key, x => x.Value))
            .Build();
    }
}
