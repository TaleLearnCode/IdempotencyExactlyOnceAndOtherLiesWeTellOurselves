using System.Net.Sockets;
using System.Text;
using Demo4.Shared;
using Demo4.Web;
using Microsoft.Azure.Cosmos;

// Demo 4 web client: Reconcile, Plan, Repair, Reconcile again. Buttons + live terminal + animated before/after.
//
//   GET  /                     the single-page UI (wwwroot)
//   GET  /api/stream           server-sent events: log lines, snapshot, reconcile result, plan, reset notices
//   POST /api/reset            seed the damaged state: order v7 Reserved=2, carrier labels L-901 and L-902
//   POST /api/reconcile        read Northstar + carrier, compare with the expected state (changes nothing)
//   POST /api/plan             propose a repair from the last reconcile (changes nothing)
//   POST /api/repair?fault=    execute the planned repair (fault: crash-after-commit | none). Re-posting = a retry
//   POST /api/repair/stale     a second repairer arrives with an old plan (must be rejected)
//   POST /api/events           the mock carrier posts its log lines here
//   GET  /api/status           TCP reachability of Cosmos DB and the carrier

var builder = WebApplication.CreateBuilder(args);
builder.Configuration.AddJsonFile("appsettings.local.json", optional: true);
builder.Configuration.AddEnvironmentVariables("DEMO4_");

var config = builder.Configuration;

string Require(string key) =>
    config[key] is { Length: > 0 } v && !v.StartsWith('<')
        ? v
        : throw new InvalidOperationException($"Configuration value '{key}' is not set. See README.md.");

var cosmosConnection = Require("Cosmos:ConnectionString");
var carrierBase = new Uri(config["Carrier:BaseUrl"] ?? "http://localhost:7204");

builder.Services.AddSingleton<EventHub>();
builder.Services.AddSingleton(_ => CosmosClientFactory.Create(cosmosConnection));
builder.Services.AddSingleton<Reconciler>();
builder.Services.AddHostedService<SnapshotPoller>();

var app = builder.Build();

app.UseDefaultFiles();
app.UseStaticFiles();

app.MapGet("/api/config", () => new
{
    orderId = DemoDefaults.OrderId,
    incidentVersion = DemoDefaults.IncidentVersion
});

app.MapPost("/api/reset", async (Reconciler r, EventHub hub) =>
{
    try { await r.ResetAsync(); return Results.Ok(); }
    catch (Exception ex)
    {
        hub.Log("system", "error", "error", $"reset failed: {ex.Message}");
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

app.MapPost("/api/repair", async (string? fault, Reconciler r, EventHub hub) =>
{
    try
    {
        if (r.Plan is null)
        {
            hub.Log("system", "warn", "info", "No plan yet. Run Reconcile, then Plan.");
            return Results.Conflict();
        }
        return Results.Ok(await r.RepairAsync(r.Plan, fault));
    }
    catch (Exception ex)
    {
        hub.Log("system", "error", "error", $"repair failed: {ex.Message}");
        return Results.Problem(ex.Message);
    }
});

app.MapPost("/api/repair/stale", async (Reconciler r, EventHub hub) =>
{
    try { return Results.Ok(await r.StaleAttemptAsync()); }
    catch (Exception ex)
    {
        hub.Log("system", "error", "error", $"stale attempt failed: {ex.Message}");
        return Results.Problem(ex.Message);
    }
});

// The mock carrier posts its log lines here. Fire-and-forget on its side: if this app is off, the carrier still works.
app.MapPost("/api/events", (DemoEvent e, EventHub hub) =>
{
    hub.Publish(e with { Source = string.IsNullOrEmpty(e.Source) ? "carrier" : e.Source, At = e.At == default ? DateTimeOffset.Now : e.At });
    return Results.Accepted();
});

app.MapGet("/api/status", async () =>
{
    var cosmosEndpoint = new Uri(cosmosConnection.Split(';', StringSplitOptions.RemoveEmptyEntries)
        .First(p => p.StartsWith("AccountEndpoint=", StringComparison.OrdinalIgnoreCase))["AccountEndpoint=".Length..]);

    var results = await Task.WhenAll(
        Probe(cosmosEndpoint.Host, cosmosEndpoint.Port),
        Probe(carrierBase.Host, carrierBase.Port));

    return new { cosmos = results[0], carrier = results[1] };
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
    Console.WriteLine($"Demo 4 web client listening on {string.Join(", ", app.Urls)}"));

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
