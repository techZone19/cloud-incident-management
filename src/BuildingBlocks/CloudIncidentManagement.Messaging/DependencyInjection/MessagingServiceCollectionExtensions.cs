
using Azure.Identity;
using Azure.Messaging.ServiceBus;
using Azure.Messaging.ServiceBus.Administration;
using CloudIncidentManagement.Contracts.Events;
using CloudIncidentManagement.Messaging.Configuration;
using MassTransit;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace CloudIncidentManagement.Messaging.DependencyInjection;

public static class MessagingServiceCollectionExtensions
{
    public static IServiceCollection AddMessagingTransport(
        this IServiceCollection services,
        IConfiguration configuration,
        Action<IBusRegistrationConfigurator>? configureBus = null,
        Action<IBusRegistrationContext, IRabbitMqBusFactoryConfigurator>?
            configureRabbitMq = null,
        Action<IBusRegistrationContext, IServiceBusBusFactoryConfigurator>?
            configureAzureServiceBus = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        var transport = MessagingTransportResolver.Resolve(configuration);

        services.AddOptions<MessagingOptions>()
            .BindConfiguration(MessagingOptions.SectionName)
            .Validate(
                options => MessagingTransportResolver.IsSupported(
                    options.Transport),
                "Messaging:Transport must be either RabbitMQ or AzureServiceBus.")
            .ValidateOnStart();

        if (transport == MessagingTransport.RabbitMq)
        {
            ConfigureRabbitMqOptions(services);
        }
        else
        {
            ConfigureAzureServiceBusOptions(services);

            if (IsEmulatorEnabled(configuration))
            {
                RegisterAzureServiceBusEmulatorClients(services);
            }
        }

        services.AddMassTransit(registration =>
        {
            configureBus?.Invoke(registration);

            if (transport == MessagingTransport.RabbitMq)
            {
                registration.UsingRabbitMq((context, cfg) =>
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

                    configureRabbitMq?.Invoke(context, cfg);
                });
            }
            else
            {
                registration.UsingAzureServiceBus((context, cfg) =>
                {
                    var settings = context
                        .GetRequiredService<IOptions<AzureServiceBusOptions>>()
                        .Value;

                    if (settings.UseEmulator)
                    {
                        cfg.Host(
                            new Uri($"sb://{settings.EmulatorHost}"),
                            context.GetRequiredService<ServiceBusClient>(),
                            context.GetRequiredService<ServiceBusAdministrationClient>());
                    }
                    else
                    {
                        var namespaceUri = new Uri(
                            $"sb://{settings.FullyQualifiedNamespace}");

                        cfg.Host(namespaceUri, host =>
                        {
                            host.TokenCredential = new DefaultAzureCredential();
                        });
                    }

                    cfg.Message<IncidentCreatedEvent>(
                        message => message.SetEntityName("incident-created"));

                    configureAzureServiceBus?.Invoke(context, cfg);
                });
            }
        });

        return services;
    }

    private static void ConfigureRabbitMqOptions(
        IServiceCollection services)
    {
        services.AddOptions<RabbitMqOptions>()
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

    private static void ConfigureAzureServiceBusOptions(
        IServiceCollection services)
    {
        services.AddOptions<AzureServiceBusOptions>()
            .BindConfiguration(AzureServiceBusOptions.SectionName)
            .Validate(
                options =>
                    options.UseEmulator
                        ? !string.IsNullOrWhiteSpace(options.ConnectionString) &&
                          !string.IsNullOrWhiteSpace(
                              options.AdministrationConnectionString) &&
                          !string.IsNullOrWhiteSpace(options.EmulatorHost)
                        : !string.IsNullOrWhiteSpace(
                              options.FullyQualifiedNamespace) &&
                          Uri.CheckHostName(
                              options.FullyQualifiedNamespace) ==
                          UriHostNameType.Dns,
                "Azure Service Bus configuration is incomplete or invalid.")
            .ValidateOnStart();
    }

    private static bool IsEmulatorEnabled(
        IConfiguration configuration)
    {
        return bool.TryParse(
                   configuration[
                       $"{AzureServiceBusOptions.SectionName}:UseEmulator"],
                   out var enabled) && enabled;
    }

    private static void RegisterAzureServiceBusEmulatorClients(
        IServiceCollection services)
    {
        services.AddSingleton<ServiceBusClient>(serviceProvider =>
        {
            var settings = serviceProvider
                .GetRequiredService<IOptions<AzureServiceBusOptions>>()
                .Value;

            return new ServiceBusClient(settings.ConnectionString);
        });

        services.AddSingleton<ServiceBusAdministrationClient>(
            serviceProvider =>
            {
                var settings = serviceProvider
                    .GetRequiredService<IOptions<AzureServiceBusOptions>>()
                    .Value;

                return new ServiceBusAdministrationClient(
                    settings.AdministrationConnectionString);
            });
    }
}
