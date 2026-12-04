using System.Text.Json;
using Microsoft.Azure.Cosmos;

namespace Demo3.Shared;

/// <summary>
/// Creates the Cosmos DB client for both the Function app and the operator console.
/// A connection string that points at localhost is treated as the local Cosmos DB emulator:
/// gateway mode, and the emulator's self-signed certificate is accepted.
/// </summary>
public static class CosmosClientFactory
{
    public static CosmosClient Create(string connectionString)
    {
        var options = new CosmosClientOptions
        {
            UseSystemTextJsonSerializerWithOptions = new JsonSerializerOptions
            {
                PropertyNamingPolicy = JsonNamingPolicy.CamelCase
            }
        };

        if (IsEmulator(connectionString))
        {
            options.ConnectionMode = ConnectionMode.Gateway;
            options.LimitToEndpoint = true;
            options.HttpClientFactory = () => new HttpClient(new HttpClientHandler
            {
                // Local emulator only: its certificate is self-signed.
                ServerCertificateCustomValidationCallback = HttpClientHandler.DangerousAcceptAnyServerCertificateValidator
            });
        }

        return new CosmosClient(connectionString, options);
    }

    /// <summary>
    /// Creates the database and container if they do not exist. Retries while the emulator is still
    /// starting, so the first run after "docker compose up" does not fail spuriously.
    /// </summary>
    public static async Task EnsureProvisionedAsync(
        CosmosClient client,
        string databaseName,
        string containerName,
        string partitionKeyPath,
        Action<string>? log = null,
        CancellationToken cancellationToken = default)
    {
        const int maxAttempts = 30;
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                var database = await client.CreateDatabaseIfNotExistsAsync(databaseName, cancellationToken: cancellationToken);
                await database.Database.CreateContainerIfNotExistsAsync(
                    new ContainerProperties(containerName, partitionKeyPath), cancellationToken: cancellationToken);
                return;
            }
            catch (Exception ex) when (attempt < maxAttempts && ex is HttpRequestException or CosmosException or TaskCanceledException)
            {
                log?.Invoke($"Cosmos DB not ready yet (attempt {attempt}/{maxAttempts}): {ex.GetType().Name}. Retrying...");
                await Task.Delay(TimeSpan.FromSeconds(2), cancellationToken);
            }
        }
    }

    private static bool IsEmulator(string connectionString)
    {
        foreach (var part in connectionString.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (part.StartsWith("AccountEndpoint=", StringComparison.OrdinalIgnoreCase)
                && Uri.TryCreate(part["AccountEndpoint=".Length..], UriKind.Absolute, out var uri))
            {
                return uri.IsLoopback;
            }
        }

        return false;
    }
}
