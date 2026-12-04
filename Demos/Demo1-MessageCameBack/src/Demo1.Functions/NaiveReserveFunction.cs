using Azure.Messaging.ServiceBus;
using Demo1.Shared;
using Microsoft.Azure.Cosmos;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Extensions.Logging;

namespace Demo1.Functions;

/// <summary>
/// THE NAIVE HANDLER. Intentionally not idempotent.
///
/// It performs a relative update (Reserved += quantity), commits it to Cosmos DB, and only then
/// settles the Service Bus message. If the message is abandoned (or the lock is lost) after the
/// commit, Service Bus redelivers it and the same relative update runs again.
///
/// Nothing here is a bug in Service Bus, Azure Functions or Cosmos DB. The composition is wrong.
/// </summary>
public sealed class NaiveReserveFunction(CosmosClient cosmos, DemoEventSink sink, ILogger<NaiveReserveFunction> logger)
{
    [Function("NaiveReserve")]
    public async Task Run(
        [ServiceBusTrigger("%DemoQueue%", Connection = "ServiceBusConnection", AutoCompleteMessages = false)]
        ServiceBusReceivedMessage message,
        ServiceBusMessageActions actions,
        FunctionContext context,
        CancellationToken cancellationToken)
    {
        var command = message.Body.ToObjectFromJson<ReserveCommand>()
            ?? throw new InvalidOperationException("Message body was not a ReserveCommand.");

        var requestedFault = message.ApplicationProperties.TryGetValue(DemoDefaults.FaultPropertyName, out var value)
            ? value?.ToString()
            : null;

        void Emit(string kind, string level, string text, int? reserved = null) => sink.Emit(new DemoEvent
        {
            Source = "function",
            Kind = kind,
            Level = level,
            Text = text,
            DeliveryCount = message.DeliveryCount,
            Reserved = reserved,
            InvocationId = context.InvocationId,
            MessageId = message.MessageId,
            At = DateTimeOffset.Now
        });

        logger.LogInformation(
            "RECEIVED  order={OrderId} deliveryCount={DeliveryCount} invocation={InvocationId} messageId={MessageId}",
            command.OrderId, message.DeliveryCount, context.InvocationId, message.MessageId);
        Emit("received", "info",
            $"RECEIVED  order={command.OrderId} deliveryCount={message.DeliveryCount} invocation={ShortId(context.InvocationId)} messageId={ShortId(message.MessageId)}");

        var container = cosmos.GetContainer(
            Environment.GetEnvironmentVariable("CosmosDatabase") ?? "demo1",
            Environment.GetEnvironmentVariable("CosmosContainer") ?? "order-workflow");

        var partitionKey = new PartitionKey(command.OrderId);
        var order = (await container.ReadItemAsync<OrderDocument>(command.OrderId, partitionKey, cancellationToken: cancellationToken)).Resource;

        // The fault fires once per order: a durable record on the document suppresses re-injection on redelivery.
        var injectFault = requestedFault == DemoDefaults.PostCommitAbandon
            && !order.FaultsFired.Contains(DemoDefaults.PostCommitAbandon);

        // --- The naive part: a relative update with no identity and no guard. ---
        order.Reserved += command.Quantity;
        order.UpdatedAt = DateTimeOffset.UtcNow;
        order.Attempts.Add(new AttemptRecord
        {
            DeliveryCount = message.DeliveryCount,
            InvocationId = context.InvocationId,
            MessageId = message.MessageId,
            At = DateTimeOffset.UtcNow,
            Outcome = injectFault ? "Committed; settlement withheld" : "Committed; completed"
        });
        if (injectFault)
        {
            order.FaultsFired.Add(DemoDefaults.PostCommitAbandon);
        }

        await container.ReplaceItemAsync(order, order.Id, partitionKey, cancellationToken: cancellationToken);
        logger.LogWarning("COMMITTED order={OrderId} reserved={Reserved}", order.OrderId, order.Reserved);
        Emit("committed", "warn", $"COMMITTED order={order.OrderId} reserved={order.Reserved}", order.Reserved);

        if (injectFault)
        {
            // Failure window: state is committed, but Service Bus never hears about it.
            logger.LogError("INJECTED  {Fault}: abandoning the message after the commit. Service Bus will redeliver it.",
                DemoDefaults.PostCommitAbandon);
            Emit("injected", "error",
                $"INJECTED  {DemoDefaults.PostCommitAbandon}: abandoning the message after the commit. Service Bus will redeliver it.",
                order.Reserved);
            await actions.AbandonMessageAsync(message, cancellationToken: cancellationToken);
            return;
        }

        await actions.CompleteMessageAsync(message, cancellationToken);
        logger.LogInformation("SETTLED   order={OrderId} message completed", order.OrderId);
        Emit("settled", "ok", $"SETTLED   order={order.OrderId} message completed", order.Reserved);
    }

    private static string ShortId(string id) => id.Length > 8 ? id[..8] : id;
}
