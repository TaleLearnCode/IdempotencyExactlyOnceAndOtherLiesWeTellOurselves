using System.Net;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Text;
using Azure.Messaging.ServiceBus;
using Lab.Shared;
using Lab.Web;
using Microsoft.Azure.Cosmos;

// Lab web client: buttons + live terminal + the two ground-truth panels (the order in Cosmos DB, the labels at the carrier).
//
//   GET  /                 the single-page UI (wwwroot)
//   GET  /api/stream       server-sent events: log lines, order snapshots, label snapshots, reset notices
//   GET  /api/state        the order document and the carrier's labels as JSON (the lab check scripts read this)
//   POST /api/reset        create/overwrite the synthetic order (Requested=1, Reserved=0) and clear the carrier
//   POST /api/send?fault=  send a ShipOrderCommand (fault: none | PostCommitAbandon | CarrierCommitThenDelay)
//   POST /api/events       the Function app and the carrier post their log lines here
//   GET  /api/status       TCP reachability of Service Bus, Cosmos DB, the Functions host and the carrier

var builder = WebApplication.CreateBuilder(args);
builder.Configuration.AddJsonFile("appsettings.local.json", optional: true);
builder.Configuration.AddEnvironmentVariables("LAB_");

var config = builder.Configuration;

string Require(string key) =>
    config[key] is { Length: > 0 } v && !v.StartsWith('<')
        ? v
        : throw new InvalidOperationException($"Configuration value '{key}' is not set. See README.md.");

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
builder.Services.AddHostedService<OrderPoller>();
builder.Services.AddHostedService<LabelsPoller>();

var app = builder.Build();

app.UseDefaultFiles();
app.UseStaticFiles(new StaticFileOptions { OnPrepareResponse = ctx => ctx.Context.Response.Headers.CacheControl = "no-cache" });   // the page differs per lab: always revalidate

app.MapGet("/api/config", () => new
{
    orderId = LabDefaults.OrderId,
    queue = queueName,
    version = "v0",
    functionPort,
    carrier = carrierUri.ToString()
});

app.MapPost("/api/reset", async (CosmosClient cosmos, HttpClient carrier, EventHub hub) =>
{
    try
    {
        hub.Reset();
        hub.Log("operator", "info", "reset", "$ reset");

        await CosmosClientFactory.EnsureProvisionedAsync(cosmos, databaseName, containerName, "/orderId",
            s => hub.Log("system", "info", "info", s));

        var order = new OrderDocument { Id = LabDefaults.OrderId, OrderId = LabDefaults.OrderId, Requested = 1, Reserved = 0 };
        await cosmos.GetContainer(databaseName, containerName).UpsertItemAsync(order, new PartitionKey(order.OrderId));

        using var response = await carrier.PostAsync("/admin/reset", null);
        response.EnsureSuccessStatusCode();

        hub.Log("operator", "ok", "reset-done",
            $"Order {order.OrderId} reset: Requested=1, Reserved=0, no labels at the carrier.", reserved: 0);
        return Results.Ok();
    }
    catch (Exception ex)
    {
        hub.Log("system", "error", "error", $"reset failed: {ex.Message}. Are the emulators and the carrier running?");
        return Results.Problem(ex.Message);
    }
});

app.MapPost("/api/send", async (string? fault, ServiceBusClient client, EventHub hub) =>
{
    var faultName = string.IsNullOrWhiteSpace(fault) ? "none" : fault;
    var known = new[] { "none", LabDefaults.PostCommitAbandon, LabDefaults.CarrierCommitThenDelay };
    var match = known.FirstOrDefault(k => string.Equals(k, faultName, StringComparison.OrdinalIgnoreCase));
    if (match is null)
    {
        return Results.BadRequest(new { error = $"Unknown fault '{faultName}'. Use one of: {string.Join(", ", known)}." });
    }

    try
    {
        await using var sender = client.CreateSender(queueName);
        var message = new ServiceBusMessage(BinaryData.FromObjectAsJson(new ShipOrderCommand(LabDefaults.OrderId, 1)))
        {
            // Set explicitly: the SDK leaves MessageId null on the object and only stamps the wire copy.
            MessageId = Guid.NewGuid().ToString("N"),
            ContentType = "application/json",
            Subject = "ShipOrder"
        };
        if (match != "none") message.ApplicationProperties[LabDefaults.FaultPropertyName] = match;

        hub.Log("operator", "info", "sending", $"$ send --fault {match}");
        await sender.SendMessageAsync(message);
        hub.Log("operator", "info", match == "none" ? "sent" : "sent-fault",
            $"SENT      ShipOrder order={LabDefaults.OrderId} messageId={message.MessageId} fault={match}");
        return Results.Ok(new { messageId = message.MessageId, fault = match });
    }
    catch (Exception ex)
    {
        hub.Log("system", "error", "error", $"send failed: {ex.Message}");
        return Results.Problem(ex.Message);
    }
});

// The Function app and the carrier post their handler lines here. Fire-and-forget on their side: if this app is off, the app still works.
app.MapPost("/api/events", (LabEvent e, EventHub hub) =>
{
    hub.Publish(e with { At = e.At == default ? DateTimeOffset.Now : e.At });
    return Results.Accepted();
});

app.MapGet("/api/state", async (CosmosClient cosmos, HttpClient carrier) =>
{
    OrderDocument? order = null;
    try
    {
        order = (await cosmos.GetContainer(databaseName, containerName)
            .ReadItemAsync<OrderDocument>(LabDefaults.OrderId, new PartitionKey(LabDefaults.OrderId))).Resource;
    }
    catch (CosmosException ex) when (ex.StatusCode == HttpStatusCode.NotFound) { }

    Label[]? labels = null;
    try { labels = await carrier.GetFromJsonAsync<Label[]>($"/labels?orderId={LabDefaults.OrderId}"); }
    catch { }

    return Results.Json(new
    {
        orderId = LabDefaults.OrderId,
        order,
        labels = labels ?? Array.Empty<Label>(),
        carrierReachable = labels is not null
    }, EventHub.Json);
});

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
    Console.WriteLine($"Lab web client listening on {string.Join(", ", app.Urls)}"));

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
