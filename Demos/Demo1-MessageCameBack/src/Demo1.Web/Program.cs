using System.Net.Sockets;
using System.Text;
using Azure.Messaging.ServiceBus;
using Demo1.Shared;
using Demo1.Web;
using Microsoft.Azure.Cosmos;

// Demo 1 web client: buttons + live terminal + animated flow.
//
//   GET  /                 the single-page UI (wwwroot)
//   GET  /api/stream       server-sent events: log lines, order snapshots, reset notices
//   POST /api/reset        create/overwrite the synthetic order (Requested=1, Reserved=0)
//   POST /api/send?fault=  send a ReserveCommand (fault: PostCommitAbandon | none)
//   POST /api/events       the Function app posts its handler log lines here
//   GET  /api/status       TCP reachability of Service Bus, Cosmos DB and the Functions host

var builder = WebApplication.CreateBuilder(args);
builder.Configuration.AddJsonFile("appsettings.local.json", optional: true);
builder.Configuration.AddEnvironmentVariables("DEMO1_");

var config = builder.Configuration;

string Require(string key) =>
    config[key] is { Length: > 0 } v && !v.StartsWith('<')
        ? v
        : throw new InvalidOperationException($"Configuration value '{key}' is not set. See README.md.");

var databaseName = config["Cosmos:Database"] ?? "demo1";
var containerName = config["Cosmos:Container"] ?? "order-workflow";
var queueName = config["ServiceBus:Queue"] ?? "demo1-fulfillment-naive";
var serviceBusConnection = Require("ServiceBus:ConnectionString");
var cosmosConnection = Require("Cosmos:ConnectionString");
var functionPort = config.GetValue("Demo:FunctionPort", 7101);

builder.Services.AddSingleton<EventHub>();
builder.Services.AddSingleton(_ => CosmosClientFactory.Create(cosmosConnection));
builder.Services.AddSingleton(_ => new ServiceBusClient(serviceBusConnection));
builder.Services.AddHostedService<OrderPoller>();

var app = builder.Build();

app.UseDefaultFiles();
app.UseStaticFiles();

app.MapGet("/api/config", () => new
{
    orderId = DemoDefaults.OrderId,
    queue = queueName,
    functionPort
});

app.MapPost("/api/reset", async (CosmosClient cosmos, EventHub hub) =>
{
    try
    {
        hub.Reset();
        hub.Log("operator", "info", "reset", "$ reset");

        await CosmosClientFactory.EnsureProvisionedAsync(cosmos, databaseName, containerName, "/orderId",
            s => hub.Log("system", "info", "info", s));

        var order = new OrderDocument { Id = DemoDefaults.OrderId, OrderId = DemoDefaults.OrderId, Requested = 1, Reserved = 0 };
        await cosmos.GetContainer(databaseName, containerName).UpsertItemAsync(order, new PartitionKey(order.OrderId));

        hub.Log("operator", "ok", "reset-done", $"Order {order.OrderId} reset: Requested=1, Reserved=0.", reserved: 0);
        return Results.Ok();
    }
    catch (Exception ex)
    {
        hub.Log("system", "error", "error", $"reset failed: {ex.Message}");
        return Results.Problem(ex.Message);
    }
});

app.MapPost("/api/send", async (string? fault, ServiceBusClient client, EventHub hub) =>
{
    try
    {
        var inject = !string.Equals(fault, "none", StringComparison.OrdinalIgnoreCase);
        var faultName = inject ? DemoDefaults.PostCommitAbandon : "none";

        await using var sender = client.CreateSender(queueName);
        var message = new ServiceBusMessage(BinaryData.FromObjectAsJson(new ReserveCommand(DemoDefaults.OrderId, 1)))
        {
            ContentType = "application/json",
            Subject = "ReserveInventory"
        };
        if (inject) message.ApplicationProperties[DemoDefaults.FaultPropertyName] = faultName;

        hub.Log("operator", "info", "sending", $"$ send --fault {faultName}");
        await sender.SendMessageAsync(message);
        hub.Log("operator", "info", inject ? "sent-fault" : "sent",
            $"SENT      ReserveInventory order={DemoDefaults.OrderId} messageId={message.MessageId} fault={faultName}",
            messageId: message.MessageId);
        return Results.Ok();
    }
    catch (Exception ex)
    {
        hub.Log("system", "error", "error", $"send failed: {ex.Message}");
        return Results.Problem(ex.Message);
    }
});

// The Function app posts its handler lines here. Fire-and-forget on its side: if this app is off, the demo still works.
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

    var sbPort = sb.IsLoopback ? 5672 : 5671;
    var results = await Task.WhenAll(
        Probe(sb.Host, sbPort),
        Probe(cosmosEndpoint.Host, cosmosEndpoint.Port),
        Probe("127.0.0.1", functionPort));

    return new { serviceBus = results[0], cosmos = results[1], functionHost = results[2] };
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
    Console.WriteLine($"Demo 1 web client listening on {string.Join(", ", app.Urls)}"));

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
