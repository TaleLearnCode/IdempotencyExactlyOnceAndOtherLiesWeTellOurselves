using Demo3.Functions;
using Demo3.Shared;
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

builder.Services.AddSingleton<DemoEventSink>();    // optional live feed to the web client; safe to leave unset
builder.Services.AddSingleton<OrderDecider>();
builder.Services.AddHostedService<OutboxRelay>();  // publishes outbox records to the carrier

builder.Build().Run();
