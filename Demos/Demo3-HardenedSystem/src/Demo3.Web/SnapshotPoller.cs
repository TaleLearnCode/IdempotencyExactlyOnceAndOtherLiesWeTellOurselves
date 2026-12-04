using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Demo3.Shared;
using Microsoft.Azure.Cosmos;

namespace Demo3.Web;

/// <summary>
/// Reads the ground truth twice a second and pushes it to the browser whenever it changes: the order, inbox, outbox and audit
/// records from Cosmos DB, and the labels the carrier actually holds. The scoreboard is derived from those, not from what any
/// component says it did.
/// </summary>
public sealed class SnapshotPoller(CosmosClient cosmos, EventHub hub, IConfiguration config) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var container = cosmos.GetContainer(config["Cosmos:Database"] ?? "demo3", config["Cosmos:Container"] ?? "order-workflow");
        var partitionKey = new PartitionKey(DemoDefaults.OrderId);
        using var carrier = new HttpClient
        {
            BaseAddress = new Uri(config["Carrier:BaseUrl"] ?? "http://localhost:7203"),
            Timeout = TimeSpan.FromSeconds(2)
        };
        string? last = null;

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                OrderDocument? order = null;
                try
                {
                    order = (await container.ReadItemAsync<OrderDocument>(DemoDefaults.OrderId, partitionKey, cancellationToken: stoppingToken)).Resource;
                }
                catch (CosmosException ex) when (ex.StatusCode == HttpStatusCode.NotFound) { }

                var inbox = order is null ? new List<InboxRecord>() : await QueryAsync<InboxRecord>(container, "inbox", partitionKey, stoppingToken);
                var outbox = order is null ? new List<OutboxRecord>() : await QueryAsync<OutboxRecord>(container, "outbox", partitionKey, stoppingToken);
                var audit = order is null ? new List<AuditRecord>() : await QueryAsync<AuditRecord>(container, "audit", partitionKey, stoppingToken);

                Label[]? labels = null;
                try { labels = await carrier.GetFromJsonAsync<Label[]>($"/labels?orderId={DemoDefaults.OrderId}", stoppingToken); }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { throw; }
                catch { /* carrier not reachable; the status pill shows it */ }

                var labelCount = labels?.Length ?? 0;
                var accepted = inbox.Count(i => i.Outcome == "ACCEPTED");
                var reserved = order?.Reserved ?? 0;

                var snapshot = new
                {
                    exists = order is not null,
                    carrierReachable = labels is not null,
                    order,
                    inbox = inbox.OrderBy(i => i.At).ToList(),
                    outbox = outbox.OrderBy(o => o.CreatedAt).ToList(),
                    audit = audit.OrderBy(a => a.At).TakeLast(30).ToList(),
                    labels = labels ?? Array.Empty<Label>(),
                    score = new
                    {
                        reserved,
                        labels = labelCount,
                        version = order?.Version ?? 0,
                        duplicates = audit.Count(a => a.Decision == "DUPLICATE"),
                        stale = audit.Count(a => a.Decision == "REJECTED_STALE"),
                        accepted,
                        // Corruption = business effects beyond the number of operations actually accepted.
                        corruption = Math.Max(0, reserved - accepted) + Math.Max(0, labelCount - accepted)
                    }
                };

                var json = JsonSerializer.Serialize(snapshot, EventHub.Json);
                if (json != last)
                {
                    last = json;
                    hub.PublishState("snapshot", json);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch
            {
                // Cosmos not reachable yet (emulator still starting, or database not created). Keep trying quietly;
                // the status pill in the UI shows the connection state.
            }

            try { await Task.Delay(500, stoppingToken); } catch (OperationCanceledException) { break; }
        }
    }

    private static async Task<List<T>> QueryAsync<T>(Container container, string type, PartitionKey partitionKey, CancellationToken cancellationToken)
    {
        var results = new List<T>();
        var iterator = container.GetItemQueryIterator<T>(
            new QueryDefinition("SELECT * FROM c WHERE c.type = @type").WithParameter("@type", type),
            requestOptions: new QueryRequestOptions { PartitionKey = partitionKey });
        while (iterator.HasMoreResults)
        {
            results.AddRange(await iterator.ReadNextAsync(cancellationToken));
        }
        return results;
    }
}
