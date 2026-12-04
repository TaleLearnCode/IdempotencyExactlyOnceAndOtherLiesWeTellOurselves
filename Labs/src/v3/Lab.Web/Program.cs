using System.Net.Sockets;
using System.Text;
using Azure.Messaging.ServiceBus;
using Lab.Shared;
using Lab.Web;
using Microsoft.Azure.Cosmos;

// Lab web client (version v3): buttons + live terminal + the ground-truth panels (what Cosmos DB stores, what the carrier
// holds) + recovery. Everything here is provided except Reconciler.cs, which you complete in Lab 4.
//
//   GET  /                     the single-page UI (wwwroot)
//   GET  /api/config           order, queue, version and the buttons this version offers
//   GET  /api/stream           server-sent events: log lines, state snapshots, reset notices
//   GET  /api/state            everything stored for the order, plus the carrier's labels, as JSON (the check scripts read this)
//   POST /api/reset            drain the queue, clear the order's partition, seed the order (v3, Requested=1, Reserved=0), clear the carrier
//   POST /api/send?scenario=   clean | abandon | stall | duplicates | stale (see the Scenarios list below)
//   POST /api/incident         seed the Lab 4 incident: order v7 with Reserved=2, carrier labels L-901 and L-902
//   POST /api/reconcile        compare Northstar, the carrier and the expected state (changes nothing)
//   POST /api/plan             propose a repair from the last reconcile (changes nothing)
//   POST /api/repair           apply the planned repair. Posting it again is a retry of the SAME repair
//   POST /api/events           the Function app and the carrier post their log lines here
//   GET  /api/status           TCP reachability of Service Bus, Cosmos DB, the Functions host and the carrier

var builder = WebApplication.CreateBuilder(args);
builder.Configuration.AddJsonFile("appsettings.local.json", optional: true);
builder.Configuration.AddEnvironmentVariables("LAB_");

var config = builder.Configuration;

string Require(string key) =>
    config[key] is { Length: > 0 } v && !v.StartsWith('<')
        ? v
        : throw new InvalidOperationException($"Configuration value '{key}' is not set. See README.md.");

const string Version = "v3";
var databaseName = config["Cosmos:Database"] ?? "lab";
var containerName = config["Cosmos:Container"] ?? "order-workflow";
var queueName = config["ServiceBus:Queue"] ?? "lab-ship-commands";
var serviceBusConnection = Require("ServiceBus:ConnectionString");
var cosmosConnection = Require("Cosmos:ConnectionString");
var functionPort = config.GetValue("Lab:FunctionPort", 7401);
var carrierUri = new Uri(config["Carrier:BaseUrl"] ?? "http://localhost:7402");

builder.Services.AddSingleton<EventHub>();
builder.Services.AddSingleton(_ => CosmosClientFactory.Create(cosmosConnection));
builder.Services.AddSingleton(_ => new ServiceBusClient(serviceBusConnection));
builder.Services.AddSingleton(_ => new HttpClient { BaseAddress = carrierUri, Timeout = TimeSpan.FromSeconds(5) });
builder.Services.AddSingleton<Reconciler>();
builder.Services.AddSingleton<StateReader>();
builder.Services.AddHostedService<StatePoller>();

var app = builder.Build();

app.UseDefaultFiles();
app.UseStaticFiles(new StaticFileOptions { OnPrepareResponse = ctx => ctx.Context.Response.Headers.CacheControl = "no-cache" });   // the page differs per lab: always revalidate

// The buttons this version offers. key = keyboard shortcut, style = primary | secondary | danger.
var actions = new object[]
{
    new { id = "reset", key = "r", label = "Reset", style = "secondary", url = "/api/reset",
          hint = "Order back to v3, Requested 1, Reserved 0; inbox, outbox and audit empty; no labels." },
    new { id = "clean", key = "1", label = "Send order (clean)", style = "primary", url = "/api/send?scenario=clean",
          hint = "One message for operation Ship:NS-10482:v3." },
    new { id = "abandon", key = "2", label = "Send + abandon after commit", style = "danger", url = "/api/send?scenario=abandon",
          hint = "The handler commits, then gives the message back. Service Bus redelivers it." },
    new { id = "stall", key = "3", label = "Send + carrier stalls", style = "danger", url = "/api/send?scenario=stall",
          hint = "The carrier creates the label, then answers too late. The outbox relay retries." },
    new { id = "duplicates", key = "4", label = "Send same operation x5", style = "primary", url = "/api/send?scenario=duplicates",
          hint = "Five separate messages, all carrying the same operation ID." },
    new { id = "stale", key = "5", label = "Send stale command", style = "danger", url = "/api/send?scenario=stale",
          hint = "Operation Ship:NS-10482:v2, decided against version 2. The order is already past it." },
    new { id = "incident", key = "i", label = "Seed incident", style = "danger", url = "/api/incident",
          hint = "The damage v0 did: order v7 with Reserved 2, and two active labels at the carrier." },
    new { id = "reconcile", key = "c", label = "Reconcile", style = "secondary", url = "/api/reconcile",
          hint = "Compare Northstar, the carrier and the expected state. Changes nothing." },
    new { id = "plan", key = "p", label = "Plan repair", style = "secondary", url = "/api/plan",
          hint = "Propose a repair from the last reconcile. Changes nothing." },
    new { id = "repair", key = "a", label = "Apply repair", style = "primary", url = "/api/repair",
          hint = "Apply the planned repair. Press it again to retry the same repair." }
};

app.MapGet("/api/config", () => new
{
    orderId = LabDefaults.OrderId,
    queue = queueName,
    version = Version,
    functionPort,
    carrier = carrierUri.ToString(),
    actions
});

app.MapPost("/api/reset", async (CosmosClient cosmos, ServiceBusClient sb, HttpClient carrier, Reconciler reconciler, EventHub hub) =>
{
    try
    {
        reconciler.Forget();
        hub.Reset();
        hub.Log("operator", "info", "reset", "$ reset");

        var drained = await DrainQueueAsync(sb, queueName);
        if (drained > 0) hub.Log("system", "info", "info", $"Removed {drained} leftover message(s) from {queueName}.");

        await CosmosClientFactory.EnsureProvisionedAsync(cosmos, databaseName, containerName, "/orderId",
            s => hub.Log("system", "info", "info", s));

        var container = cosmos.GetContainer(databaseName, containerName);
        await ClearPartitionAsync(container);

        var order = new OrderDocument
        {
            Id = LabDefaults.OrderId, OrderId = LabDefaults.OrderId,
            Requested = 1, Reserved = 0, Version = LabDefaults.InitialVersion
        };
        await container.UpsertItemAsync(order, new PartitionKey(order.OrderId));

        using var response = await carrier.PostAsync("/admin/reset", null);
        response.EnsureSuccessStatusCode();

        hub.Log("operator", "ok", "reset-done",
            $"Order {order.OrderId} reset: v{order.Version}, Requested=1, Reserved=0. Inbox, outbox and audit empty. No labels at the carrier.",
            versionAfter: order.Version);
        return Results.Ok();
    }
    catch (Exception ex)
    {
        hub.Log("system", "error", "error", $"reset failed: {ex.Message}. Are the emulators and the carrier running?");
        return Results.Problem(ex.Message);
    }
});

// Scenarios:
//   clean       one message for the real operation (Ship:NS-10482:v3, expected version 3)
//   abandon     the same, with lab.fault=PostCommitAbandon: the handler commits, then abandons, so Service Bus redelivers
//   stall       arm the carrier's CommitThenDelay fault, then send the real operation
//   duplicates  five separate messages (five message IDs), all carrying the real operation
//   stale       one message for an old operation (Ship:NS-10482:v2, expected version 2)
app.MapPost("/api/send", async (string? scenario, ServiceBusClient client, HttpClient carrier, EventHub hub) =>
{
    var name = string.IsNullOrWhiteSpace(scenario) ? "clean" : scenario.Trim().ToLowerInvariant();
    var known = new[] { "clean", "abandon", "stall", "duplicates", "stale" };
    if (!known.Contains(name))
    {
        return Results.BadRequest(new { error = $"Unknown scenario '{scenario}'. Use one of: {string.Join(", ", known)}." });
    }

    try
    {
        hub.Log("operator", "info", "sending", $"$ send --scenario {name}");

        if (name == "stall")
        {
            using var armed = await carrier.PostAsync($"/admin/fault?orderId={LabDefaults.OrderId}&fault={LabDefaults.CommitThenDelay}", null);
            armed.EnsureSuccessStatusCode();
        }

        var operationId = name == "stale" ? LabDefaults.StaleOperationId : LabDefaults.OperationId;
        var expectedVersion = name == "stale" ? LabDefaults.InitialVersion - 1 : LabDefaults.InitialVersion;
        var count = name == "duplicates" ? 5 : 1;

        await using var sender = client.CreateSender(queueName);
        var messageIds = new List<string>();
        for (var i = 0; i < count; i++)
        {
            var message = new ServiceBusMessage(BinaryData.FromObjectAsJson(
                new ShipOrderCommand(LabDefaults.OrderId, operationId, expectedVersion, 1)))
            {
                // Set explicitly: the SDK leaves MessageId null on the object and only stamps the wire copy.
                MessageId = Guid.NewGuid().ToString("N"),
                ContentType = "application/json",
                Subject = "ShipOrder"
            };
            if (name == "abandon") message.ApplicationProperties[LabDefaults.FaultPropertyName] = LabDefaults.PostCommitAbandon;

            await sender.SendMessageAsync(message);
            messageIds.Add(message.MessageId);
            hub.Log("operator", "info", "sent",
                $"SENT      ShipOrder op={operationId} expectedVersion={expectedVersion} messageId={message.MessageId[..8]}" +
                (name == "abandon" ? $" fault={LabDefaults.PostCommitAbandon}" : string.Empty) +
                (count > 1 ? $" ({i + 1} of {count})" : string.Empty),
                operationId: operationId);
        }

        return Results.Ok(new { scenario = name, operationId, expectedVersion, messageIds });
    }
    catch (Exception ex)
    {
        hub.Log("system", "error", "error", $"send failed: {ex.Message}");
        return Results.Problem(ex.Message);
    }
});

// ---- Lab 4: recovery --------------------------------------------------------------------------------------------

// Seeds the damage v0 did, as if the incident already happened: Requested 1 but Reserved 2 at version 7, two active labels.
app.MapPost("/api/incident", async (CosmosClient cosmos, ServiceBusClient sb, HttpClient carrier, Reconciler reconciler, EventHub hub) =>
{
    try
    {
        reconciler.Forget();
        hub.Reset();
        hub.Log("operator", "info", "incident", "$ seed-incident");

        await DrainQueueAsync(sb, queueName);
        await CosmosClientFactory.EnsureProvisionedAsync(cosmos, databaseName, containerName, "/orderId",
            s => hub.Log("system", "info", "info", s));

        var container = cosmos.GetContainer(databaseName, containerName);
        await ClearPartitionAsync(container);
        var order = new OrderDocument
        {
            Id = LabDefaults.OrderId, OrderId = LabDefaults.OrderId,
            Requested = 1, Reserved = 2, Version = LabDefaults.IncidentVersion
        };
        await container.UpsertItemAsync(order, new PartitionKey(order.OrderId));

        using (var r = await carrier.PostAsync("/admin/reset", null)) r.EnsureSuccessStatusCode();
        using (var r = await carrier.PostAsync($"/admin/seed?orderId={LabDefaults.OrderId}&count=2", null)) r.EnsureSuccessStatusCode();

        hub.Log("operator", "error", "incident-done",
            $"INCIDENT   order {order.OrderId} v{order.Version}: Requested=1, Reserved=2. The carrier holds L-901 and L-902. " +
            "The damage is already done.", versionAfter: order.Version);
        return Results.Ok();
    }
    catch (Exception ex)
    {
        hub.Log("system", "error", "error", $"seeding the incident failed: {ex.Message}");
        return Results.Problem(ex.Message);
    }
});

app.MapPost("/api/reconcile", async (Reconciler r, EventHub hub) =>
{
    try { return Results.Ok(await r.ReconcileAsync()); }
    catch (Exception ex)
    {
        hub.Log("system", "error", "error", $"reconcile failed: {ex.Message}");
        return Results.Problem(ex.Message);
    }
});

app.MapPost("/api/plan", async (Reconciler r, EventHub hub) =>
{
    try { return Results.Ok(await r.PlanAsync()); }
    catch (Exception ex)
    {
        hub.Log("system", "error", "error", $"plan failed: {ex.Message}");
        return Results.Problem(ex.Message);
    }
});

app.MapPost("/api/repair", async (Reconciler r, EventHub hub) =>
{
    try
    {
        if (r.Plan is null)
        {
            hub.Log("system", "warn", "info", "No plan yet. Run Reconcile, then Plan repair.");
            return Results.Conflict(new { error = "No plan yet. Run Reconcile, then Plan repair." });
        }
        return Results.Ok(await r.RepairAsync(r.Plan));
    }
    catch (Exception ex)
    {
        hub.Log("system", "error", "error", $"repair failed: {ex.Message}");
        return Results.Problem(ex.Message);
    }
});

// The Function app and the carrier post their log lines here. Fire-and-forget on their side: if this app is off, the app still works.
app.MapPost("/api/events", (LabEvent e, EventHub hub) =>
{
    hub.Publish(e with { At = e.At == default ? DateTimeOffset.Now : e.At });
    return Results.Accepted();
});

app.MapGet("/api/state", async (StateReader reader) => Results.Text((await reader.ReadAsync()).ToJsonString(), "application/json"));

app.MapGet("/api/status", async () =>
{
    var sb = new Uri(serviceBusConnection.Split(';', StringSplitOptions.RemoveEmptyEntries)
        .First(p => p.StartsWith("Endpoint=", StringComparison.OrdinalIgnoreCase))["Endpoint=".Length..]);
    var cosmosEndpoint = new Uri(cosmosConnection.Split(';', StringSplitOptions.RemoveEmptyEntries)
        .First(p => p.StartsWith("AccountEndpoint=", StringComparison.OrdinalIgnoreCase))["AccountEndpoint=".Length..]);

    var sbPort = sb.IsLoopback ? 5672 : 5671;
    var results = await Task.WhenAll(
        Probe(sb.Host, sbPort),
        Probe(cosmosEndpoint.Host, cosmosEndpoint.Port),
        Probe("127.0.0.1", functionPort),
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
    Console.WriteLine($"Lab web client ({Version}) listening on {string.Join(", ", app.Urls)}"));

app.Run();

// Removes messages left on the queue by an earlier run (for example from a different lab version), so they cannot
// change the freshly reset order. Messages a running Function currently holds a lock on are not visible here.
static async Task<int> DrainQueueAsync(ServiceBusClient client, string queue)
{
    await using var receiver = client.CreateReceiver(queue, new ServiceBusReceiverOptions { ReceiveMode = ServiceBusReceiveMode.ReceiveAndDelete });
    var total = 0;
    while (true)
    {
        var batch = await receiver.ReceiveMessagesAsync(100, TimeSpan.FromMilliseconds(500));
        if (batch.Count == 0) return total;
        total += batch.Count;
    }
}

// Deletes every document in the order's partition (order, inbox, outbox, audit, repair records).
static async Task ClearPartitionAsync(Container container)
{
    var partitionKey = new PartitionKey(LabDefaults.OrderId);
    var ids = new List<string>();
    var query = new QueryDefinition("SELECT c.id FROM c WHERE c.orderId = @o").WithParameter("@o", LabDefaults.OrderId);
    using (var iterator = container.GetItemQueryIterator<IdOnly>(query, requestOptions: new QueryRequestOptions { PartitionKey = partitionKey }))
    {
        while (iterator.HasMoreResults)
            foreach (var row in await iterator.ReadNextAsync()) ids.Add(row.Id);
    }
    foreach (var id in ids) await container.DeleteItemAsync<object>(id, partitionKey);
}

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

internal sealed class IdOnly
{
    public string Id { get; set; } = string.Empty;
}
