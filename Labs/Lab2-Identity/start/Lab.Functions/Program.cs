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

// The shipping carrier's API. The per-attempt timeout is applied in the handler, so the client itself never times out.
builder.Services.AddSingleton(_ => new HttpClient
{
    BaseAddress = new Uri(Environment.GetEnvironmentVariable("CarrierBaseUrl") ?? "http://localhost:7402"),
    Timeout = Timeout.InfiniteTimeSpan
});

// Optional live feed to the lab web client (setting "LabEventSink"). Best-effort; safe to leave unset.
builder.Services.AddSingleton<LabEventSink>();

// Lab 2: the decision that gives each operation an identity.
builder.Services.AddSingleton<OrderDecider>();

builder.Build().Run();
