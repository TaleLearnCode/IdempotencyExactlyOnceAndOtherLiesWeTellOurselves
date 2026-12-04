using Demo3.CarrierApi;
using Demo3.Shared;

// Mock carrier API for Demo 3: the idempotent downstream.
//
//   POST /labels        create a label. With an Idempotency-Key header, the same key always returns the ORIGINAL label
//                       (200 + Idempotent-Replayed: true) instead of creating another (201).
//   GET  /labels        list labels (?orderId=)
//   POST /admin/reset   forget everything; label numbers restart at L-901

var builder = WebApplication.CreateBuilder(args);
builder.Configuration.AddJsonFile("appsettings.local.json", optional: true);
builder.Configuration.AddEnvironmentVariables("DEMO3_");

builder.Services.AddSingleton<LabelStore>();
builder.Services.AddSingleton<CarrierEvents>();

var app = builder.Build();

app.MapGet("/health", () => Results.Ok(new { status = "ok" }));

app.MapPost("/labels", (CreateLabelRequest body, HttpContext context, LabelStore store, CarrierEvents events) =>
{
    var orderId = string.IsNullOrWhiteSpace(body?.OrderId) ? DemoDefaults.OrderId : body.OrderId;
    var key = context.Request.Headers[DemoDefaults.IdempotencyKeyHeader].FirstOrDefault();

    events.Emit("carrier-received", "info",
        $"RECEIVED   POST /labels order={orderId} Idempotency-Key={(string.IsNullOrEmpty(key) ? "(none)" : key)}", key);

    var (label, replayed) = store.CreateOrGet(orderId, key);

    if (replayed)
    {
        events.Emit("carrier-replayed", "ok",
            $"REPLAYED   same Idempotency-Key {key}: returning the ORIGINAL label {label.LabelId}. No second label.", key, label.LabelId);
        context.Response.Headers[DemoDefaults.ReplayedHeader] = "true";
        return Results.Ok(label);
    }

    events.Emit("carrier-created", "warn", $"CREATED    label {label.LabelId} for order={orderId} key={(string.IsNullOrEmpty(key) ? "(none)" : key)}", key, label.LabelId);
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
    Console.WriteLine($"Demo 3 mock carrier listening on {string.Join(", ", app.Urls)}"));

app.Run();

/// <summary>Body of POST /labels.</summary>
public sealed record CreateLabelRequest(string OrderId);
