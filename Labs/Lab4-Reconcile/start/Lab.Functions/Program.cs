using Lab.Functions;
using Lab.Shared;
using Microsoft.Azure.Functions.Worker.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

var builder = FunctionsApplication.CreateBuilder(args);

builder.Services.AddSingleton(_ =>
{
    var connection = Environment.GetEnvironmentVariable("CosmosConnection")
        ?? throw new InvalidOperationException("CosmosConnection is not configured.");

    // Gateway mode + certificate handling are applied automatically for a localhost (emulator) endpoint.
    return CosmosClientFactory.Create(connection);
});

// Optional live feed to the lab web client (setting "LabEventSink"). Best-effort; safe to leave unset.
builder.Services.AddSingleton<LabEventSink>();

// Lab 2: the decision that gives each operation an identity.
builder.Services.AddSingleton<OrderDecider>();

// Lab 3: publishes outbox records to the carrier, with an Idempotency-Key.
builder.Services.AddHostedService<OutboxRelay>();

builder.Build().Run();
