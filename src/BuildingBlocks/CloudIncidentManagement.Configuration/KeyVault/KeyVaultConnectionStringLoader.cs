using Azure.Identity;
using Azure.Security.KeyVault.Secrets;
using Microsoft.Extensions.Configuration;

namespace CloudIncidentManagement.Configuration.KeyVault;

public static class KeyVaultConnectionStringLoader
{
    public static Task LoadAsync(
        IConfiguration configuration,
        string secretName,
        string connectionStringName,
        CancellationToken cancellationToken = default)
    {
        return LoadAsync(
            configuration,
            secretName,
            connectionStringName,
            RetrieveSecretAsync,
            cancellationToken);
    }

    internal static Task LoadAsync(
        IConfiguration configuration,
        string secretName,
        string connectionStringName,
        Func<Uri, string, CancellationToken, Task<string>> secretRetriever,
        CancellationToken cancellationToken = default)
    {
        return LoadConfigurationValueAsync(
            configuration,
            secretName,
            $"ConnectionStrings:{connectionStringName}",
            secretRetriever,
            cancellationToken);
    }

    public static Task LoadSecretAsync(
        IConfiguration configuration,
        string secretName,
        string configurationKey,
        CancellationToken cancellationToken = default)
    {
        return LoadConfigurationValueAsync(
            configuration,
            secretName,
            configurationKey,
            RetrieveSecretAsync,
            cancellationToken);
    }

    internal static Task LoadSecretAsync(
        IConfiguration configuration,
        string secretName,
        string configurationKey,
        Func<Uri, string, CancellationToken, Task<string>> secretRetriever,
        CancellationToken cancellationToken = default)
    {
        return LoadConfigurationValueAsync(
            configuration,
            secretName,
            configurationKey,
            secretRetriever,
            cancellationToken);
    }

    private static async Task LoadConfigurationValueAsync(
        IConfiguration configuration,
        string secretName,
        string configurationKey,
        Func<Uri, string, CancellationToken, Task<string>> secretRetriever,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentException.ThrowIfNullOrWhiteSpace(secretName);
        ArgumentException.ThrowIfNullOrWhiteSpace(configurationKey);
        ArgumentNullException.ThrowIfNull(secretRetriever);

        var vaultUri = configuration["KeyVault:VaultUri"];

        // Local development: retain the existing .env or User Secrets value.
        if (string.IsNullOrWhiteSpace(vaultUri))
        {
            return;
        }

        if (!Uri.TryCreate(vaultUri, UriKind.Absolute, out var uri) ||
            uri.Scheme != Uri.UriSchemeHttps)
        {
            throw new InvalidOperationException(
                "KeyVault:VaultUri must be a valid HTTPS URI.");
        }

        var secretValue = await secretRetriever(
            uri,
            secretName,
            cancellationToken);

        if (string.IsNullOrWhiteSpace(secretValue))
        {
            throw new InvalidOperationException(
                $"Key Vault secret '{secretName}' is empty.");
        }

        configuration[configurationKey] = secretValue;
    }

    private static async Task<string> RetrieveSecretAsync(
        Uri vaultUri,
        string secretName,
        CancellationToken cancellationToken)
    {
        var client = new SecretClient(
            vaultUri,
            new DefaultAzureCredential());

        var response = await client.GetSecretAsync(
            secretName,
            cancellationToken: cancellationToken);

        return response.Value.Value;
    }
}
