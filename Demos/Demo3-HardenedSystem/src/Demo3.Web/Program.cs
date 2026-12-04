using System.Net;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Text;
using Azure.Messaging.ServiceBus;
using Demo3.Shared;
using Demo3.Web;
using Microsoft.Azure.Cosmos;

// Demo 3 web client: buttons for the three experiments, a live terminal, an animated view of the hardened design, and a scoreboard.
//
//   GET  /                          the single-page UI (wwwroot)
//   GET  /api/stream                server-sent events: log lines, state snapshots, reset notices
//   POST /api/reset                 reset the order (version 3, nothing reserved), clear inbox/outbox/audit, reset the carrier
//   POST /api/experiment/{a|b|c}    A: redelivery (fail after commit)  B: same operation, new MessageId  C: stale command
//   POST /api/carrier/replay        replay the carrier call with the same Idempotency-Key (what a relay retry looks like)
//   POST /api/events                the Function, outbox relay and carrier post their log lines here
//   GET  /api/status                reachability of Service Bus, Cosmos DB, the Functions host and the carrier

var builder = WebApplication.CreateBuilder(args);
builder.Configuration.AddJsonFile("appsettings.local.json", optional: true);
builder.Configuration.AddEnvironmentVariables("DEMO3_");

var config = builder.Configuration;

string Require(string key) =>
    config[key] is { Length: > 0 } v && !v.StartsWith('<')
        ? v
        : throw new InvalidOperationException($"Configuration value '{key}' is not set. See README.md.");

var databaseName = config["Cosmos:Database"] ?? "demo3";
var containerName = config["Cosmos:Container"] ?? "order-workflow";
var queueName = config["ServiceBus:Queue"] ?? "demo3-ship-commands";
var serviceBusConnection = Require("ServiceBus:ConnectionString");
var cosmosConnection = Require("Cosmos:ConnectionString");
var carrierUri = new Uri(config["Carrier:BaseUrl"] ?? "http://localhost:7203");
var functionPort = config.GetValue("Demo:FunctionPort", 7103);

builder.Services.AddSingleton<EventHub>();
builder.Services.AddSingleton(_ => CosmosClientFactory.Create(cosmosConnection));
builder.Services.AddSingleton(_ => new ServiceBusClient(serviceBusConnection));
builder.Services.AddSingleton(_ => new HttpClient { BaseAddress = carrierUri, Timeout = TimeSpan.FromSeconds(5) });
builder.Services.AddHostedService<SnapshotPoller>();

var app = builder.Build();

app.UseDefaultFiles();
app.UseStaticFiles();

app.MapGet("/api/config", () => new
{
    orderId = DemoDefaults.OrderId,
    queue = queueName,
    operationV3 = DemoDefaults.OperationV3,
    operationV2 = DemoDefaults.OperationV2,
    initialVersion = DemoDefaults.InitialVersion
});

app.MapPost("/api/reset", async (CosmosClient cosmos, HttpClient carrier, EventHub hub) =>
{
    try
    {
        hub.Reset();
        hub.Log("operator", "info", "cmd", "$ reset");

        await CosmosClientFactory.EnsureProvisionedAsync(cosmos, databaseName, containerName, "/orderId",
            s => hub.Log("system", "info", "info", s));

        var container = cosmos.GetContainer(databaseName, containerName);
        var partitionKey = new PartitionKey(DemoDefaults.OrderId);

        // Clear everything stored for this order (order, inbox, outbox, audit), then seed it at version 3.
        var ids = new List<string>();
        var iterator = container.GetItemQueryIterator<IdOnly>(
            new QueryDefinition("SELECT c.id FROM c WHERE c.orderId = @orderId").WithParameter("@orderId", DemoDefaults.OrderId),
            requestOptions: new QueryRequestOptions { PartitionKey = partitionKey });
        while (iterator.HasMoreResults)
        {
            foreach (var item in await iterator.ReadNextAsync()) ids.Add(item.Id);
        }
        foreach (var id in ids)
        {
            await container.DeleteItemAsync<object>(id, partitionKey);
        }

        await container.UpsertItemAsync(new OrderDocument
        {
            Id = DemoDefaults.OrderId,
            OrderId = DemoDefaults.OrderId,
            Requested = 1,
            Reserved = 0,
            Version = DemoDefaults.InitialVersion
        }, partitionKey);

        using var response = await carrier.PostAsync("/admin/reset", null);
        response.EnsureSuccessStatusCode();

        hub.Log("operator", "ok", "reset-done",
            $"Order {DemoDefaults.OrderId} reset: version {DemoDefaults.InitialVersion}, requested 1, reserved 0. Inbox, outbox and audit empty. Carrier has no labels.");
        return Results.Ok();
    }
    catch (Exception ex)
    {
        hub.Log("system", "error", "error", $"reset failed: {ex.Message}");
        return Results.Problem(ex.Message);
    }
});

app.MapPost("/api/experiment/{which}", async (string which, ServiceBusClient client, EventHub hub) =>
{
    ShipCommand command;
    bool fault;
    string label;
    switch (which.ToLowerInvariant())
    {
        case "a":   // Redelivery: the operation commits, then the message is abandoned. Service Bus redelivers it.
            command = new ShipCommand(DemoDefaults.OrderId, DemoDefaults.OperationV3, DemoDefaults.InitialVersion, 1);
            fault = true;
            label = "send --experiment A (redelivery)  --fault PostCommitAbandon";
            break;
        case "b":   // Same logical operation, a brand-new transport message.
            command = new ShipCommand(DemoDefaults.OrderId, DemoDefaults.OperationV3, DemoDefaults.InitialVersion, 1);
            fault = false;
            label = "send --experiment B (same operation, new MessageId)";
            break;
        case "c":   // An old command that believes the order is still at version 2.
            command = new ShipCommand(DemoDefaults.OrderId, DemoDefaults.OperationV2, 2, 1);
            fault = false;
            label = "send --experiment C (stale command, expectedVersion 2)";
            break;
        default:
            return Results.NotFound();
    }

    try
    {
        var messageId = Guid.NewGuid().ToString("N");
        var message = new ServiceBusMessage(BinaryData.FromObjectAsJson(command))
        {
            MessageId = messageId,
            ContentType = "application/json",
            Subject = "ShipOrder"
        };
        if (fault) message.ApplicationProperties[DemoDefaults.FaultPropertyName] = DemoDefaults.PostCommitAbandon;

        await using var sender = client.CreateSender(queueName);
        hub.Log("operator", "info", "cmd", $"$ {label}");
        await sender.SendMessageAsync(message);
        hub.Log("operator", "info", "sent",
            $"SENT      ShipOrder op={command.OperationId} expectedVersion={command.ExpectedVersion} messageId={messageId[..8]} fault={(fault ? DemoDefaults.PostCommitAbandon : "none")}",
            command.OperationId, messageId, command.ExpectedVersion);
        return Results.Ok();
    }
    catch (Exception ex)
    {
        hub.Log("system", "error", "error", $"send failed: {ex.Message}");
        return Results.Problem(ex.Message);
    }
});

// What a relay retry looks like: send the very same carrier call again, with the same Idempotency-Key.
app.MapPost("/api/carrier/replay", async (CosmosClient cosmos, HttpClient carrier, EventHub hub) =>
{
    try
    {
        var container = cosmos.GetContainer(databaseName, containerName);
        OutboxRecord outbox;
        try
        {
            outbox = (await container.ReadItemAsync<OutboxRecord>($"outbox:{DemoDefaults.OperationV3}",
                new PartitionKey(DemoDefaults.OrderId))).Resource;
        }
        catch (CosmosException ex) when (ex.StatusCode == HttpStatusCode.NotFound)
        {
            hub.Log("system", "warn", "info", "Nothing to replay yet: run experiment A first so there is an outbox record.");
            return Results.Problem("No outbox record yet. Run experiment A first.", statusCode: StatusCodes.Status409Conflict);
        }

        hub.Log("operator", "info", "cmd", $"$ replay-carrier  --key {outbox.OperationId}");
        using var request = new HttpRequestMessage(HttpMethod.Post, "/labels")
        {
            Content = JsonContent.Create(new { orderId = outbox.OrderId })
        };
        request.Headers.Add(DemoDefaults.IdempotencyKeyHeader, outbox.OperationId);

        using var response = await carrier.SendAsync(request);
        response.EnsureSuccessStatusCode();
        var label = await response.Content.ReadFromJsonAsync<Label>();
        var replayed = response.Headers.Contains(DemoDefaults.ReplayedHeader);

        hub.Log("operator", "ok", "info",
            $"REPLAY    carrier answered {(int)response.StatusCode}: label {label?.LabelId}, replayed={(replayed ? "true" : "false")}");
        return Results.Ok();
    }
    catch (Exception ex)
    {
        hub.Log("system", "error", "error", $"replay failed: {ex.Message}");
        return Results.Problem(ex.Message);
    }
});

// The Function, the outbox relay and the carrier post their log lines here. Fire-and-forget on their side: if this app is
// off, the demo still works.
app.MapPost("/api/events", (DemoEvent e, EventHub hub) =>
{
    hub.Publish(e with { Source = string.IsNullOrEmpty(e.Source) ? "function" : e.Source, At = e.At == default ? DateTimeOffset.Now : e.At });
    return Results.Accepted();
});

app.MapGet("/api/status", async () =>
{
    var sb = new Uri(serviceBusConnection.Split(';', StringSplitOptions.RemoveEmptyEntries)
        .First(p => p.StartsWith("Endpoint=", StringComparison.OrdinalIgnoreCase))["Endpoint=".Length..]);
    var cosmosEndpoint = new Uri(cosmosConnection.Split(';', StringSplitOptions.RemoveEmptyEntries)
        .First(p => p.StartsWith("AccountEndpoint=", StringComparison.OrdinalIgnoreCase))["AccountEndpoint=".Length..]);

    var results = await Task.WhenAll(
        Probe(sb.Host, sb.IsLoopback ? 5672 : 5671),
        Probe(cosmosEndpoint.Host, cosmosEndpoint.Port),
        Probe("localhost", functionPort),
        Probe(carrierUri.Host, carrierUri.Port));

    return new { serviceBus = results[0], cosmos = results[1], functionHost = results[2], carrier = results[3] };
});

app.MapGet("/api/stream", async (HttpContext ctx, EventHub hub, CancellationToken ct) =>
{
    ctx.Response.Headers.ContentType = "text/event-stream";
    ctx.Response.Headers.CacheControl = "no-cache";
    ctx.Response.Headers["X-Accel-Buffering"] = "no";

    var (reader, snapshot, unsubscribe) = hub.Subscribe();
    try
    {
        await ctx.Response.Body.FlushAsync(ct);

        var writeLock = new SemaphoreSlim(1, 1);
        async Task WriteRawAsync(string text)
        {
            await writeLock.WaitAsync(ct);
            try
            {
                await ctx.Response.Body.WriteAsync(Encoding.UTF8.GetBytes(text), ct);
                await ctx.Response.Body.FlushAsync(ct);
            }
            finally { writeLock.Release(); }
        }
        Task WriteAsync(Frame f) => WriteRawAsync($"event: {f.Name}\ndata: {f.Json}\n\n");

        foreach (var f in snapshot) await WriteAsync(f);

        // A heartbeat comment every 15 s keeps proxies and the browser from timing the stream out.
        using var heartbeat = new PeriodicTimer(TimeSpan.FromSeconds(15));
        var beat = Task.Run(async () =>
        {
            while (await heartbeat.WaitForNextTickAsync(ct)) await WriteRawAsync(": ping\n\n");
        }, ct);

        await foreach (var f in reader.ReadAllAsync(ct)) await WriteAsync(f);
        await beat;
    }
    catch (OperationCanceledException) { /* browser went away */ }
    finally
    {
        unsubscribe();
    }
});

app.Lifetime.ApplicationStarted.Register(() =>
    Console.WriteLine($"Demo 3 web client listening on {string.Join(", ", app.Urls)}"));

app.Run();

static async Task<bool> Probe(string host, int port)
{
    try
    {
        using var client = new TcpClient();
        using var cts = new CancellationTokenSource(800);
        await client.ConnectAsync(host, port, cts.Token);
        return true;
    }
    catch
    {
        return false;
    }
}

/// <summary>Projection used when deleting every document for the order.</summary>
public sealed class IdOnly
{
    public string Id { get; set; } = string.Empty;
}
