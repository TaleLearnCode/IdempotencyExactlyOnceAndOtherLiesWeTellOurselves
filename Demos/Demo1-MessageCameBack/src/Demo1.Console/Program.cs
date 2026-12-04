using Azure.Messaging.ServiceBus;
using Demo1.Shared;
using Microsoft.Azure.Cosmos;
using Microsoft.Extensions.Configuration;

// Operator console for Demo 1.
//
//   reset [orderId]                      create/overwrite the synthetic order: Requested=1, Reserved=0
//   send  [orderId] [--fault none]       send ReserveCommand (default fault: PostCommitAbandon)
//   watch [orderId]                      live dashboard; Ctrl+C to exit
//   show  [orderId]                      print the dashboard once

var config = new ConfigurationBuilder()
    .SetBasePath(AppContext.BaseDirectory)
    .AddJsonFile("appsettings.json", optional: false)
    .AddJsonFile("appsettings.local.json", optional: true)
    .AddEnvironmentVariables("DEMO1_")   // e.g. DEMO1_Cosmos__ConnectionString
    .Build();

if (args.Length == 0 || args[0] is "-h" or "--help")
{
    Console.WriteLine("Usage: Demo1.Console <reset|send|watch|show> [orderId] [--fault none|PostCommitAbandon]");
    return 0;
}

var command = args[0].ToLowerInvariant();
var orderId = args.Skip(1).FirstOrDefault(a => !a.StartsWith("--")) ?? DemoDefaults.OrderId;
var fault = DemoDefaults.PostCommitAbandon;
var faultIndex = Array.IndexOf(args, "--fault");
if (faultIndex >= 0 && faultIndex + 1 < args.Length)
{
    fault = args[faultIndex + 1];
}

var databaseName = config["Cosmos:Database"] ?? "demo1";
var containerName = config["Cosmos:Container"] ?? "order-workflow";
var cosmos = CosmosClientFactory.Create(Require("Cosmos:ConnectionString"));
var container = cosmos.GetContainer(databaseName, containerName);

switch (command)
{
    case "reset":
        await ResetAsync();
        break;
    case "send":
        await SendAsync();
        break;
    case "watch":
        await WatchAsync();
        break;
    case "show":
        Render(await ReadAsync(), clear: false);
        break;
    default:
        Console.Error.WriteLine($"Unknown command '{command}'.");
        return 1;
}

return 0;

string Require(string key) =>
    config[key] is { Length: > 0 } v && !v.StartsWith('<')
        ? v
        : throw new InvalidOperationException($"Configuration value '{key}' is not set. See README.md.");

async Task ResetAsync()
{
    // Creates the database and container on first use (the local emulator starts empty).
    await CosmosClientFactory.EnsureProvisionedAsync(cosmos, databaseName, containerName, "/orderId", Console.WriteLine);

    var order = new OrderDocument { Id = orderId, OrderId = orderId, Requested = 1, Reserved = 0 };
    await container.UpsertItemAsync(order, new PartitionKey(orderId));
    Console.WriteLine($"Order {orderId} reset: Requested=1, Reserved=0.");
}

async Task SendAsync()
{
    await using var client = new ServiceBusClient(Require("ServiceBus:ConnectionString"));
    await using var sender = client.CreateSender(config["ServiceBus:Queue"] ?? "demo1-fulfillment-naive");

    var message = new ServiceBusMessage(BinaryData.FromObjectAsJson(new ReserveCommand(orderId, 1)))
    {
        ContentType = "application/json",
        Subject = "ReserveInventory"
    };
    if (!fault.Equals("none", StringComparison.OrdinalIgnoreCase))
    {
        message.ApplicationProperties[DemoDefaults.FaultPropertyName] = fault;
    }

    await sender.SendMessageAsync(message);
    Console.WriteLine($"Sent ReserveInventory for {orderId} (MessageId {message.MessageId}, fault: {fault}).");
}

async Task<OrderDocument?> ReadAsync()
{
    try
    {
        return (await container.ReadItemAsync<OrderDocument>(orderId, new PartitionKey(orderId))).Resource;
    }
    catch (CosmosException ex) when (ex.StatusCode == System.Net.HttpStatusCode.NotFound)
    {
        return null;
    }
}

async Task WatchAsync()
{
    using var cts = new CancellationTokenSource();
    Console.CancelKeyPress += (_, e) => { e.Cancel = true; cts.Cancel(); };
    Console.Clear();
    while (!cts.IsCancellationRequested)
    {
        Render(await ReadAsync(), clear: true);
        try { await Task.Delay(500, cts.Token); } catch (OperationCanceledException) { }
    }
}

void Render(OrderDocument? order, bool clear)
{
    if (clear) Console.SetCursorPosition(0, 0);

    void Line(string label, string value, ConsoleColor? color = null)
    {
        Console.Write($"  {label,-18}");
        if (color is { } c) Console.ForegroundColor = c;
        Console.Write(value.PadRight(60));
        Console.ResetColor();
        Console.WriteLine();
    }

    Console.ForegroundColor = ConsoleColor.Cyan;
    Console.WriteLine($"  NORTHSTAR PARTS  ·  ORDER {orderId}".PadRight(78));
    Console.ResetColor();
    Console.WriteLine("".PadRight(78));

    if (order is null)
    {
        Console.WriteLine("  (order not found: run 'reset')".PadRight(78));
        return;
    }

    var over = order.Reserved > order.Requested;
    Line("Requested", order.Requested.ToString());
    Line("Reserved", order.Reserved.ToString(), over ? ConsoleColor.Red : ConsoleColor.Green);
    Line("Fault fired", order.FaultsFired.Count == 0 ? "-" : string.Join(", ", order.FaultsFired));
    Line("Updated", order.UpdatedAt.ToLocalTime().ToString("HH:mm:ss.fff"));
    Console.WriteLine("".PadRight(78));
    Console.WriteLine("  DELIVERY ATTEMPTS".PadRight(78));
    Console.WriteLine($"  {"#",-3}{"DeliveryCount",-15}{"Invocation",-12}{"Outcome",-46}");

    var i = 1;
    foreach (var a in order.Attempts)
    {
        var invocation = a.InvocationId.Length > 8 ? a.InvocationId[..8] : a.InvocationId;
        Console.WriteLine($"  {i++,-3}{a.DeliveryCount,-15}{invocation,-12}{a.Outcome,-46}");
    }

    // Clear any leftover lines from a longer previous frame.
    for (var pad = 0; pad < 4; pad++) Console.WriteLine("".PadRight(78));

    if (over)
    {
        Console.ForegroundColor = ConsoleColor.Red;
        Console.WriteLine($"  Reserved: {order.Reserved}   (one logical order, {order.Attempts.Count} business effects)".PadRight(78));
        Console.ResetColor();
    }
    else
    {
        Console.WriteLine("".PadRight(78));
    }
}
