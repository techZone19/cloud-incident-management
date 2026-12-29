using CloudIncidentManagement.Configuration.KeyVault;
using Microsoft.Extensions.Configuration;

namespace CloudIncidentManagement.Configuration.UnitTests;

public class KeyVaultConnectionStringLoaderTests
{
    [Fact]
    public async Task LoadAsync_ShouldPreserveLocalConfiguration_WhenVaultUriIsMissing()
    {
        var configuration = CreateConfiguration(
            ("ConnectionStrings:IncidentDatabase", "local-connection"));

        var retrieverCalled = false;

        await KeyVaultConnectionStringLoader.LoadAsync(
            configuration,
            "incident-worker-sql-connection-string",
            "IncidentDatabase",
            (_, _, _) =>
            {
                retrieverCalled = true;
                return Task.FromResult("azure-connection");
            });

        Assert.False(retrieverCalled);

        Assert.Equal(
            "local-connection",
            configuration["ConnectionStrings:IncidentDatabase"]);
    }

    [Fact]
    public async Task LoadAsync_ShouldLoadSecretIntoCorrectConnectionString()
    {
        var configuration = CreateConfiguration(
            ("KeyVault:VaultUri", "https://example.vault.azure.net/"));

        Uri? receivedUri = null;
        string? receivedSecretName = null;

        await KeyVaultConnectionStringLoader.LoadAsync(
            configuration,
            "incident-worker-sql-connection-string",
            "IncidentDatabase",
            (uri, secretName, _) =>
            {
                receivedUri = uri;
                receivedSecretName = secretName;
                return Task.FromResult("azure-connection");
            });

        Assert.Equal(
            new Uri("https://example.vault.azure.net/"),
            receivedUri);

        Assert.Equal(
            "incident-worker-sql-connection-string",
            receivedSecretName);

        Assert.Equal(
            "azure-connection",
            configuration["ConnectionStrings:IncidentDatabase"]);
    }

    [Theory]
    [InlineData("not-a-uri")]
    [InlineData("http://example.vault.azure.net/")]
    public async Task LoadAsync_ShouldRejectInvalidVaultUri(string vaultUri)
    {
        var configuration = CreateConfiguration(
            ("KeyVault:VaultUri", vaultUri));

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            KeyVaultConnectionStringLoader.LoadAsync(
                configuration,
                "incident-worker-sql-connection-string",
                "IncidentDatabase",
                (_, _, _) => Task.FromResult("connection")));
    }

    [Fact]
    public async Task LoadAsync_ShouldFail_WhenSecretIsEmpty()
    {
        var configuration = CreateConfiguration(
            ("KeyVault:VaultUri", "https://example.vault.azure.net/"));

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            KeyVaultConnectionStringLoader.LoadAsync(
                configuration,
                "incident-worker-sql-connection-string",
                "IncidentDatabase",
                (_, _, _) => Task.FromResult(" ")));
    }

    [Fact]
    public async Task LoadAsync_ShouldPropagateSecretRetrievalFailure()
    {
        var configuration = CreateConfiguration(
            ("KeyVault:VaultUri", "https://example.vault.azure.net/"));

        var expectedException = new InvalidOperationException(
            "Access denied.");

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => KeyVaultConnectionStringLoader.LoadAsync(
                configuration,
                "incident-worker-sql-connection-string",
                "IncidentDatabase",
                (_, _, _) => Task.FromException<string>(
                    expectedException)));

        Assert.Same(expectedException, exception);
    }

    [Fact]
    public async Task LoadSecretAsync_ShouldPreserveLocalConfiguration_WhenVaultUriIsMissing()
    {
        var configuration = CreateConfiguration(
            ("Redis:Configuration", "local-redis-connection"));

        var retrieverCalled = false;

        await KeyVaultConnectionStringLoader.LoadSecretAsync(
            configuration,
            "incident-query-redis-connection-string",
            "Redis:Configuration",
            (_, _, _) =>
            {
                retrieverCalled = true;
                return Task.FromResult("azure-redis-connection");
            });

        Assert.False(retrieverCalled);

        Assert.Equal(
            "local-redis-connection",
            configuration["Redis:Configuration"]);
    }

    [Fact]
    public async Task LoadSecretAsync_ShouldLoadSecretIntoCorrectConfigurationKey()
    {
        var configuration = CreateConfiguration(
            ("KeyVault:VaultUri", "https://example.vault.azure.net/"));

        Uri? receivedUri = null;
        string? receivedSecretName = null;

        await KeyVaultConnectionStringLoader.LoadSecretAsync(
            configuration,
            "incident-query-redis-connection-string",
            "Redis:Configuration",
            (uri, secretName, _) =>
            {
                receivedUri = uri;
                receivedSecretName = secretName;
                return Task.FromResult("azure-redis-connection");
            });

        Assert.Equal(
            new Uri("https://example.vault.azure.net/"),
            receivedUri);

        Assert.Equal(
            "incident-query-redis-connection-string",
            receivedSecretName);

        Assert.Equal(
            "azure-redis-connection",
            configuration["Redis:Configuration"]);
    }

    [Theory]
    [InlineData("not-a-uri")]
    [InlineData("http://example.vault.azure.net/")]
    public async Task LoadSecretAsync_ShouldRejectInvalidVaultUri(string vaultUri)
    {
        var configuration = CreateConfiguration(
            ("KeyVault:VaultUri", vaultUri));

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            KeyVaultConnectionStringLoader.LoadSecretAsync(
                configuration,
                "incident-query-redis-connection-string",
                "Redis:Configuration",
                (_, _, _) => Task.FromResult("redis-connection")));
    }

    [Fact]
    public async Task LoadSecretAsync_ShouldFail_WhenSecretIsEmpty()
    {
        var configuration = CreateConfiguration(
            ("KeyVault:VaultUri", "https://example.vault.azure.net/"));

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            KeyVaultConnectionStringLoader.LoadSecretAsync(
                configuration,
                "incident-query-redis-connection-string",
                "Redis:Configuration",
                (_, _, _) => Task.FromResult(" ")));
    }

    [Fact]
    public async Task LoadSecretAsync_ShouldPropagateSecretRetrievalFailure()
    {
        var configuration = CreateConfiguration(
            ("KeyVault:VaultUri", "https://example.vault.azure.net/"));

        var expectedException = new InvalidOperationException(
            "Access denied.");

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => KeyVaultConnectionStringLoader.LoadSecretAsync(
                configuration,
                "incident-query-redis-connection-string",
                "Redis:Configuration",
                (_, _, _) => Task.FromException<string>(
                    expectedException)));

        Assert.Same(expectedException, exception);
    }

    private static IConfiguration CreateConfiguration(
        params (string Key, string Value)[] settings)
    {
        var values = settings.ToDictionary(
            setting => setting.Key,
            setting => (string?)setting.Value);

        return new ConfigurationBuilder()
            .AddInMemoryCollection(values)
            .Build();
    }
}
