using Demo1.Functions;
using Demo1.Shared;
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

// Optional live feed to the Demo 1 web client (setting "DemoEventSink"). Best-effort; safe to leave unset.
builder.Services.AddSingleton<DemoEventSink>();

builder.Build().Run();
