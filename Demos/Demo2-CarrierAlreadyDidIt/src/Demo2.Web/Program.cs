using System.Net.Sockets;
using System.Text;
using Demo2.Shared;
using Demo2.Web;

// Demo 2 web client: Northstar's (naive) shipping client, plus buttons, a live terminal and an animated sequence diagram.
//
//   GET  /                 the single-page UI (wwwroot)
//   GET  /api/stream       server-sent events: log lines, carrier label snapshots, Northstar attempt state, reset notices
//   POST /api/reset        reset the carrier and Northstar's attempts
//   POST /api/ship?fault=  first request (fault: CommitThenDelay | none). Returns when the attempt ends (response or timeout)
//   POST /api/retry        the naive retry (only after a timeout)
//   POST /api/events       the mock carrier posts its log lines here
//   GET  /api/status       reachability of the carrier API

var builder = WebApplication.CreateBuilder(args);
builder.Configuration.AddJsonFile("appsettings.local.json", optional: true);
builder.Configuration.AddEnvironmentVariables("DEMO2_");

var config = builder.Configuration;
var carrierUri = new Uri(config["Carrier:BaseUrl"] ?? "http://localhost:7202");

builder.Services.AddSingleton<EventHub>();
builder.Services.AddSingleton<NorthstarShipping>();
builder.Services.AddHostedService<LabelsPoller>();

var app = builder.Build();

app.UseDefaultFiles();
app.UseStaticFiles();

app.MapGet("/api/config", (NorthstarShipping northstar) => new
{
    orderId = DemoDefaults.OrderId,
    timeoutMs = northstar.TimeoutMs,
    carrier = carrierUri.ToString()
});

app.MapPost("/api/reset", async (NorthstarShipping northstar) =>
{
    try
    {
        await northstar.ResetAsync();
        return Results.Ok();
    }
    catch (Exception ex)
    {
        return Results.Problem(ex.Message);
    }
});

app.MapPost("/api/ship", async (string? fault, NorthstarShipping northstar) =>
{
    var inject = !string.Equals(fault, "none", StringComparison.OrdinalIgnoreCase);
    var attempt = await northstar.SendAsync(inject);
    return Results.Ok(new { outcome = attempt.Outcome, attempt = attempt.Number });
});

app.MapPost("/api/retry", async (NorthstarShipping northstar) =>
{
    var attempt = await northstar.RetryAsync();
    return attempt is null
        ? Results.Problem("Nothing to retry: the last attempt did not time out.", statusCode: StatusCodes.Status409Conflict)
        : Results.Ok(new { outcome = attempt.Outcome, attempt = attempt.Number });
});

// The mock carrier posts its handler lines here. Fire-and-forget on its side: if this app is off, the carrier still works.
app.MapPost("/api/events", (DemoEvent e, EventHub hub) =>
{
    hub.Publish(e with { Source = string.IsNullOrEmpty(e.Source) ? "carrier" : e.Source, At = e.At == default ? DateTimeOffset.Now : e.At });
    return Results.Accepted();
});

app.MapGet("/api/status", async () => new { carrier = await Probe(carrierUri.Host, carrierUri.Port) });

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
    Console.WriteLine($"Demo 2 web client listening on {string.Join(", ", app.Urls)}"));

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
