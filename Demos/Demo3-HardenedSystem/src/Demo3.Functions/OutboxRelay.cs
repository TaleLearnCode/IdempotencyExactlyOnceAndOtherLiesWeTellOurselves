using System.Net.Http.Json;
using Demo3.Shared;
using Microsoft.Azure.Cosmos;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Demo3.Functions;

/// <summary>
/// The outbox relay: finds outbox records that are still Pending and publishes them to the carrier, with the operation ID
/// as the Idempotency-Key. If the relay crashes, times out or publishes twice, the carrier sees the same key again and
/// returns the original label instead of creating another.
///
/// This is deliberately small: a polling loop in the Function host. A production relay might use the Cosmos DB change feed.
/// </summary>
public sealed class OutboxRelay(CosmosClient cosmos, DemoEventSink sink, ILogger<OutboxRelay> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var http = new HttpClient
        {
            BaseAddress = new Uri(Environment.GetEnvironmentVariable("CarrierBaseUrl") ?? "http://localhost:7203"),
            Timeout = TimeSpan.FromSeconds(5)
        };
        var container = cosmos.GetContainer(
            Environment.GetEnvironmentVariable("CosmosDatabase") ?? "demo3",
            Environment.GetEnvironmentVariable("CosmosContainer") ?? "order-workflow");

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await PublishPendingAsync(container, http, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                // Cosmos not ready (database not created yet) or carrier down. Quietly try again.
                logger.LogDebug(ex, "Outbox relay pass failed; will retry.");
            }

            try { await Task.Delay(500, stoppingToken); } catch (OperationCanceledException) { break; }
        }
    }

    private async Task PublishPendingAsync(Container container, HttpClient http, CancellationToken cancellationToken)
    {
        var query = new QueryDefinition("SELECT * FROM c WHERE c.type = 'outbox' AND c.status = 'Pending'");
        var pending = new List<OutboxRecord>();
        var iterator = container.GetItemQueryIterator<OutboxRecord>(query);
        while (iterator.HasMoreResults)
        {
            pending.AddRange(await iterator.ReadNextAsync(cancellationToken));
        }

        foreach (var record in pending)
        {
            var text = $"RELAY     publishing outbox {record.OperationId} to the carrier with Idempotency-Key={record.OperationId}";
            logger.LogInformation("{Line}", text);
            Emit("relay-publish", "info", text, record.OperationId, null);

            using var request = new HttpRequestMessage(HttpMethod.Post, "/labels")
            {
                Content = JsonContent.Create(new { orderId = record.OrderId })
            };
            request.Headers.Add(DemoDefaults.IdempotencyKeyHeader, record.OperationId);

            using var response = await http.SendAsync(request, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                Emit("info", "warn", $"RELAY     carrier answered {(int)response.StatusCode}; the outbox record stays Pending and will be retried", record.OperationId, null);
                continue;
            }

            var label = await response.Content.ReadFromJsonAsync<Label>(cancellationToken);
            var replayed = response.Headers.Contains(DemoDefaults.ReplayedHeader);

            record.Status = "Published";
            record.LabelId = label?.LabelId;
            record.Attempts += 1;
            record.PublishedAt = DateTimeOffset.UtcNow;
            await container.ReplaceItemAsync(record, record.Id, new PartitionKey(record.OrderId),
                new ItemRequestOptions { IfMatchEtag = record.ETag }, cancellationToken);

            text = $"RELAY     outbox {record.OperationId} marked Published: label {record.LabelId}" +
                   (replayed ? " (the carrier recognised the key)" : string.Empty);
            logger.LogInformation("{Line}", text);
            Emit("relay-done", "ok", text, record.OperationId, record.LabelId);
        }
    }

    private void Emit(string kind, string level, string text, string operationId, string? labelId) => sink.Emit(new DemoEvent
    {
        Source = "relay",
        Kind = kind,
        Level = level,
        Text = text,
        OperationId = operationId,
        LabelId = labelId,
        At = DateTimeOffset.Now
    });
}
