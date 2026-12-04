using Demo4.CarrierApi;
using Demo4.Shared;

// Mock carrier API for Demo 4.
//
//   GET  /labels                  list labels, Active and Cancelled (?orderId=)
//   POST /labels/{id}/cancel      cancel a label. Idempotent: cancelling it again changes nothing (200 + Idempotent-Replayed: true)
//   POST /admin/seed              create the incident: two Active labels for the order (L-901, L-902)
//   POST /admin/reset             forget everything; label numbers restart at L-901

var builder = WebApplication.CreateBuilder(args);
builder.Configuration.AddJsonFile("appsettings.local.json", optional: true);
builder.Configuration.AddEnvironmentVariables("DEMO4_");

builder.Services.AddSingleton<LabelStore>();
builder.Services.AddSingleton<CarrierEvents>();

var app = builder.Build();

app.MapGet("/health", () => Results.Ok(new { status = "ok" }));

app.MapGet("/labels", (string? orderId, LabelStore store) => store.List(orderId));

app.MapPost("/labels/{id}/cancel", (string id, HttpContext context, LabelStore store, CarrierEvents events) =>
{
    var key = context.Request.Headers[DemoDefaults.IdempotencyKeyHeader].FirstOrDefault();
    events.Emit("carrier-received", "info",
        $"RECEIVED   POST /labels/{id}/cancel Idempotency-Key={(string.IsNullOrEmpty(key) ? "(none)" : key)}", id);

    var (label, already) = store.Cancel(id);
    if (label is null)
    {
        events.Emit("error", "error", $"NOT FOUND  label {id} does not exist", id);
        return Results.NotFound();
    }

    if (already)
    {
        events.Emit("carrier-cancel-noop", "ok", $"NO-OP      label {id} was already cancelled. Nothing changed.", id);
        context.Response.Headers[DemoDefaults.ReplayedHeader] = "true";
        return Results.Ok(label);
    }

    events.Emit("carrier-cancelled", "warn", $"CANCELLED  label {id} is now Cancelled", id);
    return Results.Ok(label);
});

app.MapPost("/admin/seed", (string? orderId, int? count, LabelStore store, CarrierEvents events) =>
{
    var order = string.IsNullOrWhiteSpace(orderId) ? DemoDefaults.OrderId : orderId;
    var created = store.Seed(order, count ?? 2);
    events.Emit("info", "info", $"SEEDED     {string.Join(", ", created.Select(l => l.LabelId))} Active for order={order}");
    return Results.Ok(created);
});

app.MapPost("/admin/reset", (LabelStore store, CarrierEvents events) =>
{
    store.Reset();
    events.Emit("info", "info", "RESET      carrier cleared; next label will be L-901");
    return Results.Ok();
});

app.Lifetime.ApplicationStarted.Register(() =>
    Console.WriteLine($"Demo 4 mock carrier listening on {string.Join(", ", app.Urls)}"));

app.Run();
