using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Lab.Shared;
using Microsoft.Azure.Cosmos;

namespace Lab.Web;

/// <summary>
/// Reads the ground truth: every document stored in the order's partition (the order, inbox, outbox, audit and repair
/// records, whichever this version has), and the labels the carrier holds. The browser panels and GET /api/state (which
/// the lab check scripts read) both use this. It reports what is stored, independent of what the logs claim.
/// </summary>
public sealed class StateReader(CosmosClient cosmos, HttpClient carrier, Reconciler reconciler, IConfiguration config)
{
    private readonly string _database = config["Cosmos:Database"] ?? "lab";
    private readonly string _container = config["Cosmos:Container"] ?? "order-workflow";

    public async Task<JsonObject> ReadAsync(CancellationToken cancellationToken = default)
    {
        var state = new JsonObject { ["orderId"] = LabDefaults.OrderId };
        var byType = new Dictionary<string, JsonArray>(StringComparer.OrdinalIgnoreCase);

        try
        {
            var query = new QueryDefinition("SELECT * FROM c WHERE c.orderId = @o").WithParameter("@o", LabDefaults.OrderId);
            using var iterator = cosmos.GetContainer(_database, _container).GetItemQueryIterator<JsonElement>(
                query, requestOptions: new QueryRequestOptions { PartitionKey = new PartitionKey(LabDefaults.OrderId) });
            while (iterator.HasMoreResults)
            {
                foreach (var item in await iterator.ReadNextAsync(cancellationToken))
                {
                    if (JsonNode.Parse(item.GetRawText()) is not JsonObject doc) continue;
                    foreach (var key in doc.Select(p => p.Key).Where(k => k.StartsWith('_')).ToList()) doc.Remove(key);
                    var type = doc["type"]?.GetValue<string>() ?? "order";
                    if (!byType.TryGetValue(type, out var list)) byType[type] = list = new JsonArray();
                    list.Add(doc);
                }
            }
            state["cosmosReachable"] = true;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            // Emulator not reachable, or the database is not created yet (press Reset).
            state["cosmosReachable"] = false;
        }

        state["order"] = byType.TryGetValue("order", out var orders) && orders.Count > 0 ? orders[0]!.DeepClone() : null;
        state["inbox"] = Sorted(byType, "inbox", "at");
        state["audit"] = Sorted(byType, "audit", "at");
        if (byType.ContainsKey("outbox")) state["outbox"] = Sorted(byType, "outbox", "createdAt");
        state["repairs"] = Sorted(byType, "repair", "createdAt");
        state["repairAudit"] = Sorted(byType, "repair-audit", "at");

        // The reconciler's last result and plan live in memory (they change nothing until the repair is applied).
        state["reconcile"] = reconciler.Last is null ? null : JsonSerializer.SerializeToNode(reconciler.Last, EventHub.Json);
        state["plan"] = reconciler.Plan is null ? null : JsonSerializer.SerializeToNode(reconciler.Plan, EventHub.Json);

        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(2));
            var labels = await carrier.GetFromJsonAsync<JsonArray>($"/labels?orderId={LabDefaults.OrderId}", timeout.Token);
            state["labels"] = labels ?? new JsonArray();
            state["carrierReachable"] = true;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            state["labels"] = new JsonArray();
            state["carrierReachable"] = false;
        }

        return state;
    }

    private static JsonArray Sorted(Dictionary<string, JsonArray> byType, string type, string timeField)
    {
        if (!byType.TryGetValue(type, out var list)) return new JsonArray();
        return new JsonArray(list
            .OrderBy(n => n?[timeField]?.ToString() is { } s && DateTimeOffset.TryParse(s, out var d) ? d : DateTimeOffset.MinValue)
            .Select(n => n!.DeepClone())
            .ToArray());
    }
}

/// <summary>Pushes the state to the browser a couple of times a second, whenever it changes.</summary>
public sealed class StatePoller(StateReader reader, EventHub hub) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        string? last = null;
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var json = (await reader.ReadAsync(stoppingToken)).ToJsonString();
                if (json != last)
                {
                    last = json;
                    hub.PublishState("state", json);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch
            {
                // Keep trying quietly; the status pills show what is unreachable.
            }

            try { await Task.Delay(400, stoppingToken); } catch (OperationCanceledException) { break; }
        }
    }
}
