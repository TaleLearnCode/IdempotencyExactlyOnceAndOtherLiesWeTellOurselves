using System.Net;
using System.Text.Json;
using Lab.Shared;
using Microsoft.Azure.Cosmos;

namespace Lab.Web;

/// <summary>
/// Reads the order document from Cosmos DB a couple of times a second and pushes it to the browser
/// whenever it changes. This is the "ground truth" panel: it shows what is actually stored,
/// independent of what the Function says it did.
/// </summary>
public sealed class OrderPoller(CosmosClient cosmos, EventHub hub, IConfiguration config) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var container = cosmos.GetContainer(config["Cosmos:Database"] ?? "lab", config["Cosmos:Container"] ?? "order-workflow");
        string? last = null;

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                string json;
                try
                {
                    var order = (await container.ReadItemAsync<OrderDocument>(LabDefaults.OrderId,
                        new PartitionKey(LabDefaults.OrderId), cancellationToken: stoppingToken)).Resource;
                    json = JsonSerializer.Serialize(new { exists = true, order }, EventHub.Json);
                }
                catch (CosmosException ex) when (ex.StatusCode == HttpStatusCode.NotFound)
                {
                    json = JsonSerializer.Serialize(new { exists = false }, EventHub.Json);
                }

                if (json != last)
                {
                    last = json;
                    hub.PublishState("order", json);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch
            {
                // Cosmos not reachable yet (emulator still starting, or database not created). Keep trying quietly;
                // the status pills in the UI show the connection state.
            }

            try { await Task.Delay(400, stoppingToken); } catch (OperationCanceledException) { break; }
        }
    }
}
