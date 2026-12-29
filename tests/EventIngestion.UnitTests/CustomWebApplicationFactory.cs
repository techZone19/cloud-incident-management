
using CloudIncidentManagement.Contracts.Events;
using EventIngestion.Api.Messaging;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Moq;

namespace EventIngestion.UnitTests;

public class CustomWebApplicationFactory
    : WebApplicationFactory<Program>
{
    public Mock<IEventPublisher> EventPublisherMock { get; } = new();

    public CustomWebApplicationFactory()
    {
        EventPublisherMock
            .Setup(publisher => publisher.PublishAsync(
                It.IsAny<IncidentCreatedEvent>(),
                It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
    }

    protected override void ConfigureWebHost(
        IWebHostBuilder builder)
    {
        builder.ConfigureAppConfiguration((context, config) =>
        {
            config.AddInMemoryCollection(
                new Dictionary<string, string?>
                {
                    ["RabbitMQ:UserName"] = "test-user",
                    ["RabbitMQ:Password"] = "test-password"
                });
        });

        builder.ConfigureTestServices(services =>
        {
            services
                .AddAuthentication(options =>
                {
                    options.DefaultAuthenticateScheme =
                        TestAuthenticationHandler.SchemeName;
                    options.DefaultChallengeScheme =
                        TestAuthenticationHandler.SchemeName;
                    options.DefaultForbidScheme =
                        TestAuthenticationHandler.SchemeName;
                })
                .AddScheme<AuthenticationSchemeOptions, TestAuthenticationHandler>(
                    TestAuthenticationHandler.SchemeName,
                    _ => { });

            services.RemoveAll<IEventPublisher>();
            services.AddSingleton<IEventPublisher>(
                EventPublisherMock.Object);
        });
    }
}
