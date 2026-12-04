using Lab.Carrier;
using Lab.Shared;

// Mock carrier API for the labs (v1 to v3). This project is provided: you do not edit it in any lab.
//
//   POST /labels                create a shipping label for an order. With an Idempotency-Key header, a key the carrier
//                               has seen before returns the ORIGINAL label (200 + Idempotent-Replayed: true) instead of
//                               creating another (201). Without the header every request creates a new label.
//   GET  /labels                list labels (?orderId=)
//   POST /labels/{id}/cancel    cancel a label. Cancelling it again changes nothing (200 + Idempotent-Replayed: true)
//   POST /admin/fault           arm a fault for the next label request of an order (?orderId=&fault=CommitThenDelay)
//   POST /admin/seed            create labels directly (?orderId=&count=), for the Lab 4 incident
//   POST /admin/reset           forget everything; label numbers restart at L-901
//
// The CommitThenDelay fault commits the label and then holds the response back, long enough for the caller to give up.
// That is the unknown-outcome failure: the effect happened, the caller never found out.

var builder = WebApplication.CreateBuilder(args);
builder.Configuration.AddJsonFile("appsettings.local.json", optional: true);
builder.Configuration.AddEnvironmentVariables("LAB_");

builder.Services.AddSingleton<LabelStore>();
builder.Services.AddSingleton<CarrierEvents>();

var app = builder.Build();

app.MapGet("/health", () => Results.Ok(new { status = "ok" }));

app.MapPost("/labels", async (CreateLabelRequest body, HttpContext context, LabelStore store, CarrierEvents events, IConfiguration config) =>
{
    var orderId = string.IsNullOrWhiteSpace(body?.OrderId) ? LabDefaults.OrderId : body.OrderId;
    var requestId = context.Request.Headers[LabDefaults.RequestIdHeader].FirstOrDefault();
    var key = context.Request.Headers[LabDefaults.IdempotencyKeyHeader].FirstOrDefault();
    var keyText = string.IsNullOrEmpty(key) ? "(none)" : key;

    events.Emit("received", "info", $"RECEIVED   POST /labels order={orderId} request={requestId ?? "(none)"} Idempotency-Key={keyText}");

    var (label, replayed) = store.CreateOrGet(orderId, requestId, key);
    if (replayed)
    {
        events.Emit("replayed", "ok",
            $"REPLAYED   Idempotency-Key {key} seen before: returning the ORIGINAL label {label.LabelId}. No new label.", label.LabelId);
        context.Response.Headers[LabDefaults.ReplayedHeader] = "true";
        return Results.Ok(label);
    }

    // The effect: the label now exists. From here on the carrier has done what it was asked to do.
    events.Emit("committed", "warn", $"COMMITTED  label {label.LabelId} created for order={orderId} key={keyText}", label.LabelId);

    if (store.TryConsumeFault(orderId, LabDefaults.CommitThenDelay))
    {
        var stallMs = config.GetValue("Carrier:StallMs", 10000);
        events.Emit("stalling", "error",
            $"STALLING   {label.LabelId} is committed, but the response is held back {stallMs} ms (fault: {LabDefaults.CommitThenDelay})",
            label.LabelId);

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

app.MapPost("/labels/{id}/cancel", (string id, HttpContext context, LabelStore store, CarrierEvents events) =>
{
    var key = context.Request.Headers[LabDefaults.IdempotencyKeyHeader].FirstOrDefault();
    events.Emit("received", "info", $"RECEIVED   POST /labels/{id}/cancel Idempotency-Key={(string.IsNullOrEmpty(key) ? "(none)" : key)}", id);

    var (label, already) = store.Cancel(id);
    if (label is null)
    {
        events.Emit("error", "error", $"NOT FOUND  label {id} does not exist", id);
        return Results.NotFound();
    }

    if (already)
    {
        events.Emit("cancel-noop", "ok", $"NO-OP      label {id} was already cancelled. Nothing changed.", id);
        context.Response.Headers[LabDefaults.ReplayedHeader] = "true";
        return Results.Ok(label);
    }

    events.Emit("cancelled", "warn", $"CANCELLED  label {id} is now Cancelled", id);
    return Results.Ok(label);
});

app.MapPost("/admin/fault", (string? orderId, string? fault, LabelStore store, CarrierEvents events) =>
{
    var order = string.IsNullOrWhiteSpace(orderId) ? LabDefaults.OrderId : orderId;
    if (!string.Equals(fault, LabDefaults.CommitThenDelay, StringComparison.OrdinalIgnoreCase))
    {
        return Results.BadRequest(new { error = $"Unknown fault '{fault}'. Use {LabDefaults.CommitThenDelay}." });
    }

    store.ArmFault(order, LabDefaults.CommitThenDelay);
    events.Emit("armed", "info", $"ARMED      the next label request for order={order} will commit, then stall ({LabDefaults.CommitThenDelay})");
    return Results.Ok();
});

app.MapPost("/admin/seed", (string? orderId, int? count, LabelStore store, CarrierEvents events) =>
{
    var order = string.IsNullOrWhiteSpace(orderId) ? LabDefaults.OrderId : orderId;
    var created = store.Seed(order, count ?? 2);
    events.Emit("seeded", "info", $"SEEDED     {string.Join(", ", created.Select(l => l.LabelId))} Active for order={order}");
    return Results.Ok(created);
});

app.MapPost("/admin/reset", (LabelStore store, CarrierEvents events) =>
{
    store.Reset();
    events.Emit("info", "info", "RESET      carrier cleared; next label will be L-901");
    return Results.Ok();
});

app.Lifetime.ApplicationStarted.Register(() =>
    Console.WriteLine($"Lab mock carrier listening on {string.Join(", ", app.Urls)}"));

app.Run();
