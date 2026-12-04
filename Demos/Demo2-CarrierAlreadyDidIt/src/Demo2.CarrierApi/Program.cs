using Demo2.CarrierApi;
using Demo2.Shared;

// Mock carrier API for Demo 2.
//
//   POST /labels        create a shipping label for an order
//   GET  /labels        list labels (?orderId=)
//   POST /admin/reset   forget everything (labels, injected faults); label numbers restart at L-901
//
// This carrier is deliberately NOT idempotent: every POST /labels creates a new label. When the request carries
// "X-Demo-Fault: CommitThenDelay" it commits the label and then holds the response back (once per order), long enough
// for the client to give up. That is the unknown-outcome failure: the effect happened, the caller never found out.

var builder = WebApplication.CreateBuilder(args);
builder.Configuration.AddJsonFile("appsettings.local.json", optional: true);
builder.Configuration.AddEnvironmentVariables("DEMO2_");

builder.Services.AddSingleton<LabelStore>();
builder.Services.AddSingleton<CarrierEvents>();

var app = builder.Build();

app.MapGet("/health", () => Results.Ok(new { status = "ok" }));

app.MapPost("/labels", async (CreateLabelRequest body, HttpContext context, LabelStore store, CarrierEvents events, IConfiguration config) =>
{
    var orderId = string.IsNullOrWhiteSpace(body?.OrderId) ? DemoDefaults.OrderId : body.OrderId;
    var requestId = context.Request.Headers[DemoDefaults.RequestIdHeader].FirstOrDefault() ?? Guid.NewGuid().ToString("N")[..8];
    var fault = context.Request.Headers[DemoDefaults.FaultHeader].FirstOrDefault();

    events.Emit("received", "info", $"RECEIVED   POST /labels order={orderId} request={requestId}");

    // The effect: the label now exists. From here on the carrier has done what it was asked to do.
    var label = store.Create(orderId, requestId);
    events.Emit("committed", "warn", $"COMMITTED  label {label.LabelId} created for order={orderId}", label.LabelId);

    if (string.Equals(fault, DemoDefaults.CommitThenDelay, StringComparison.OrdinalIgnoreCase)
        && store.TryFireFault(orderId, DemoDefaults.CommitThenDelay))
    {
        var stallMs = config.GetValue("Carrier:StallMs", 10000);
        events.Emit("stalling", "error",
            $"STALLING   {label.LabelId} is committed, but the response is held back {stallMs} ms (fault: {DemoDefaults.CommitThenDelay})",
            label.LabelId, stallMs);

        // Deliberately ignores RequestAborted: the carrier keeps going after the client has given up.
        await Task.Delay(stallMs);

        if (context.RequestAborted.IsCancellationRequested)
        {
            events.Emit("response-lost", "error",
                $"RESPONSE LOST  the client had already given up; the 201 for {label.LabelId} went nowhere", label.LabelId);
            return Results.StatusCode(499);
        }
    }

    events.Emit("responded", "ok", $"RESPONDED  201 Created {label.LabelId}", label.LabelId);
    return Results.Created($"/labels/{label.LabelId}", label);
});

app.MapGet("/labels", (string? orderId, LabelStore store) => store.List(orderId));

app.MapPost("/admin/reset", (LabelStore store, CarrierEvents events) =>
{
    store.Reset();
    events.Emit("info", "info", "RESET      carrier cleared; next label will be L-901");
    return Results.Ok();
});

app.Lifetime.ApplicationStarted.Register(() =>
    Console.WriteLine($"Demo 2 mock carrier listening on {string.Join(", ", app.Urls)}"));

app.Run();
