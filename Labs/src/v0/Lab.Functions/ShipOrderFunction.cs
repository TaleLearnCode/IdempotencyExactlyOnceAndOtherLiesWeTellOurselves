using System.Net.Http.Json;
using Azure.Messaging.ServiceBus;
using Lab.Shared;
using Microsoft.Azure.Cosmos;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Extensions.Logging;

namespace Lab.Functions;

/// <summary>
/// THE NAIVE HANDLER (version v0). Intentionally not idempotent.
///
/// For every message it does three things, in this order:
///   1. reserves stock with a relative update (Reserved += quantity) and commits it to Cosmos DB;
///   2. asks the carrier for a shipping label (POST /labels, 5 second timeout);
///   3. settles the Service Bus message: Complete on success, Abandon if the carrier call failed.
///
/// If the message comes back (an abandon, a lost lock), step 1 runs again and the stock is reserved twice.
/// If the carrier commits the label but its answer is lost, step 2 runs again and a second label is created.
///
/// Nothing here is a bug in Service Bus, Azure Functions, Cosmos DB or the carrier. The composition is wrong.
/// Labs 2 to 4 fix it one failure at a time.
/// </summary>
public sealed class ShipOrderFunction(CosmosClient cosmos, HttpClient carrier, LabEventSink sink, ILogger<ShipOrderFunction> logger)
{
    [Function("ShipOrder")]
    public async Task Run(
        [ServiceBusTrigger("%LabQueue%", Connection = "ServiceBusConnection", AutoCompleteMessages = false)]
        ServiceBusReceivedMessage message,
        ServiceBusMessageActions actions,
        FunctionContext context,
        CancellationToken cancellationToken)
    {
        var command = message.Body.ToObjectFromJson<ShipOrderCommand>()
            ?? throw new InvalidOperationException("Message body was not a ShipOrderCommand.");

        var requestedFault = message.ApplicationProperties.TryGetValue(LabDefaults.FaultPropertyName, out var value)
            ? value?.ToString()
            : null;

        var timeoutMs = int.TryParse(Environment.GetEnvironmentVariable("CarrierTimeoutMs"), out var t) ? t : 5000;

        void Emit(string kind, string level, string text, int? reserved = null, string? labelId = null) => sink.Emit(new LabEvent
        {
            Source = "function",
            Kind = kind,
            Level = level,
            Text = text,
            DeliveryCount = message.DeliveryCount,
            Reserved = reserved,
            LabelId = labelId,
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
            Environment.GetEnvironmentVariable("CosmosDatabase") ?? "lab",
            Environment.GetEnvironmentVariable("CosmosContainer") ?? "order-workflow");

        var partitionKey = new PartitionKey(command.OrderId);
        var order = (await container.ReadItemAsync<OrderDocument>(command.OrderId, partitionKey, cancellationToken: cancellationToken)).Resource;

        // A fault fires once per order: a durable record on the document suppresses re-injection on redelivery.
        var abandonAfterCommit = requestedFault == LabDefaults.PostCommitAbandon
            && !order.FaultsFired.Contains(LabDefaults.PostCommitAbandon);
        var stallCarrier = requestedFault == LabDefaults.CarrierCommitThenDelay
            && !order.FaultsFired.Contains(LabDefaults.CarrierCommitThenDelay);

        // --- Step 1, the naive part: a relative update with no identity and no guard. ---
        order.Reserved += command.Quantity;
        order.UpdatedAt = DateTimeOffset.UtcNow;
        var attempt = new AttemptRecord
        {
            DeliveryCount = message.DeliveryCount,
            InvocationId = context.InvocationId,
            MessageId = message.MessageId,
            At = DateTimeOffset.UtcNow,
            Outcome = abandonAfterCommit ? "Reserved; settlement withheld" : "Reserved; calling carrier"
        };
        order.Attempts.Add(attempt);
        if (abandonAfterCommit) order.FaultsFired.Add(LabDefaults.PostCommitAbandon);
        if (stallCarrier) order.FaultsFired.Add(LabDefaults.CarrierCommitThenDelay);

        await container.ReplaceItemAsync(order, order.Id, partitionKey, cancellationToken: cancellationToken);
        logger.LogWarning("COMMITTED order={OrderId} reserved={Reserved}", order.OrderId, order.Reserved);
        Emit("committed", "warn", $"COMMITTED order={order.OrderId} reserved={order.Reserved}", order.Reserved);

        if (abandonAfterCommit)
        {
            // Failure window: state is committed, but Service Bus never hears about it.
            logger.LogError("INJECTED  {Fault}: abandoning the message after the commit. Service Bus will redeliver it.",
                LabDefaults.PostCommitAbandon);
            Emit("injected", "error",
                $"INJECTED  {LabDefaults.PostCommitAbandon}: abandoning the message after the commit. Service Bus will redeliver it.",
                order.Reserved);
            await actions.AbandonMessageAsync(message, cancellationToken: cancellationToken);
            return;
        }

        // --- Step 2: ask the carrier for a label. "I did not get an answer" is treated as "it failed". ---
        var requestId = Guid.NewGuid().ToString("N")[..8];   // changes on every attempt on purpose: no operation identity
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(timeoutMs);

        using var request = new HttpRequestMessage(HttpMethod.Post, "/labels")
        {
            Content = JsonContent.Create(new CreateLabelRequest(order.OrderId))
        };
        request.Headers.Add(LabDefaults.RequestIdHeader, requestId);
        if (stallCarrier) request.Headers.Add(LabDefaults.CarrierFaultHeader, LabDefaults.CommitThenDelay);

        logger.LogInformation("CARRIER   POST /labels order={OrderId} request={RequestId} (will wait {TimeoutMs} ms)",
            order.OrderId, requestId, timeoutMs);
        Emit("carrier-request", "info",
            $"CARRIER   POST /labels order={order.OrderId} request={requestId} (will wait {timeoutMs} ms)", order.Reserved);

        Label? label = null;
        string? failure = null;
        try
        {
            using var response = await carrier.SendAsync(request, timeout.Token);
            response.EnsureSuccessStatusCode();
            label = await response.Content.ReadFromJsonAsync<Label>(timeout.Token);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            failure = $"no response after {timeoutMs} ms (did it work? we cannot tell)";
        }
        catch (HttpRequestException ex)
        {
            failure = ex.Message;
        }

        if (label is null)
        {
            // The naive reaction: that failed, so give the message back and let Service Bus try again.
            attempt.Outcome = "Reserved; carrier call failed; abandoned";
            order.UpdatedAt = DateTimeOffset.UtcNow;
            await container.ReplaceItemAsync(order, order.Id, partitionKey, cancellationToken: cancellationToken);

            logger.LogError("CARRIER   failed: {Failure}. Abandoning the message so it is retried.", failure);
            Emit("carrier-failed", "error", $"CARRIER   failed: {failure}. Abandoning the message so it is retried.", order.Reserved);
            await actions.AbandonMessageAsync(message, cancellationToken: cancellationToken);
            return;
        }

        attempt.Outcome = $"Reserved; label {label.LabelId}; completed";
        order.UpdatedAt = DateTimeOffset.UtcNow;
        await container.ReplaceItemAsync(order, order.Id, partitionKey, cancellationToken: cancellationToken);
        logger.LogInformation("CARRIER   label {LabelId} created for order={OrderId}", label.LabelId, order.OrderId);
        Emit("carrier-ok", "ok", $"CARRIER   201 Created label={label.LabelId}", order.Reserved, label.LabelId);

        // --- Step 3: settle. ---
        await actions.CompleteMessageAsync(message, cancellationToken);
        logger.LogInformation("SETTLED   order={OrderId} message completed", order.OrderId);
        Emit("settled", "ok", $"SETTLED   order={order.OrderId} message completed", order.Reserved, label.LabelId);
    }

    private static string ShortId(string id) => id.Length > 8 ? id[..8] : id;
}
