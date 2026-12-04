using System.Net.Http.Json;
using Azure.Messaging.ServiceBus;
using Lab.Shared;
using Microsoft.Azure.Cosmos;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Extensions.Logging;

namespace Lab.Functions;

/// <summary>
/// THE HANDLER (version v1). The same trigger and the same injectable failure as v0, but the stock reservation now goes
/// through <see cref="OrderDecider"/>: operation identity, inbox, expected version, committed atomically. Redelivery, a
/// second message carrying the same operation, and stale commands can no longer change the order a second time.
///
/// The carrier call is still the v0 call: no idempotency key, and "no answer" is treated as "it failed". So when the
/// carrier commits a label but its answer is lost, the redelivery asks again and a second label appears. Lab 3 fixes that.
/// </summary>
public sealed class ShipOrderFunction(
    OrderDecider decider, CosmosClient cosmos, HttpClient carrier, LabEventSink sink, ILogger<ShipOrderFunction> logger)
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

        void Emit(string kind, string level, string text, Decision? d = null, string? labelId = null) => sink.Emit(new LabEvent
        {
            Source = "function",
            Kind = kind,
            Level = level,
            Text = text,
            OperationId = command.OperationId,
            MessageId = message.MessageId,
            DeliveryCount = message.DeliveryCount,
            VersionBefore = d?.VersionBefore,
            VersionAfter = d?.VersionAfter,
            LabelId = labelId,
            InvocationId = context.InvocationId,
            At = DateTimeOffset.Now
        });

        void Log(LogLevel level, string kind, string eventLevel, string text, Decision? d = null, string? labelId = null)
        {
            logger.Log(level, "{Line}", text);
            Emit(kind, eventLevel, text, d, labelId);
        }

        Log(LogLevel.Information, "received", "info",
            $"RECEIVED  op={command.OperationId} expectedVersion={command.ExpectedVersion} deliveryCount={message.DeliveryCount} " +
            $"invocation={Short(context.InvocationId)} messageId={Short(message.MessageId)}");

        var container = cosmos.GetContainer(
            Environment.GetEnvironmentVariable("CosmosDatabase") ?? "lab",
            Environment.GetEnvironmentVariable("CosmosContainer") ?? "order-workflow");
        var partitionKey = new PartitionKey(command.OrderId);

        // --- Step 1: the decision. ---
        // LAB: begin 2.4 Route the command through the OrderDecider instead of reserving directly.
        var decision = await decider.DecideAsync(command, message.MessageId, message.DeliveryCount, context.InvocationId, cancellationToken);
        // LAB: start
        //> // v0 behaviour: reserve directly, with no identity and no guard.
        //> var order = (await container.ReadItemAsync<OrderDocument>(command.OrderId, partitionKey, cancellationToken: cancellationToken)).Resource;
        //> order.Reserved += command.Quantity;
        //> order.UpdatedAt = DateTimeOffset.UtcNow;
        //> await container.ReplaceItemAsync(order, order.Id, partitionKey, cancellationToken: cancellationToken);
        //> var decision = new Decision(Outcomes.Accepted, order.Version, order.Version, order);
        // LAB: end

        switch (decision.Outcome)
        {
            case Outcomes.Accepted:
                Log(LogLevel.Warning, "accepted", "warn",
                    $"ACCEPTED  op={command.OperationId} order v{decision.VersionBefore} -> v{decision.VersionAfter} " +
                    $"reserved={decision.Order.Reserved} " +
                    (decision.VersionAfter != decision.VersionBefore
                        ? "(order + inbox + audit in one commit)"
                        : "(the order version did not change and no inbox record was written: nothing here remembers this operation)"), decision);
                break;

            case Outcomes.Duplicate:
                Log(LogLevel.Information, "duplicate", "ok",
                    $"DUPLICATE op={command.OperationId} is already in the inbox. No business change; order stays " +
                    $"v{decision.VersionAfter}, reserved={decision.Order.Reserved}", decision);
                break;

            default:
                Log(LogLevel.Warning, "stale", "warn",
                    $"REJECTED_STALE op={command.OperationId} expectedVersion={command.ExpectedVersion} but the order is " +
                    $"v{decision.VersionBefore}. Stale transition refused; nothing changed.", decision);
                break;
        }

        // Failure window, as in v0: the decision is committed, but Service Bus never hears about it. Fires on the first
        // delivery only, so the redelivery shows what the handler does with a message it has seen before.
        if (requestedFault == LabDefaults.PostCommitAbandon && message.DeliveryCount == 1 && decision.Outcome == Outcomes.Accepted)
        {
            Log(LogLevel.Error, "injected", "error",
                $"INJECTED  {LabDefaults.PostCommitAbandon}: abandoning the message after the commit. Service Bus will redeliver it.", decision);
            await actions.AbandonMessageAsync(message, cancellationToken: cancellationToken);
            return;
        }

        if (decision.Outcome == Outcomes.RejectedStale)
        {
            await CompleteAsync();
            return;
        }

        // --- Step 2: the carrier. Only if this order has no label recorded yet. ---
        if (decision.Order.LabelId is not null)
        {
            Log(LogLevel.Information, "carrier-skip", "ok",
                $"CARRIER   order already has label {decision.Order.LabelId}; not asking again", decision, decision.Order.LabelId);
            await CompleteAsync();
            return;
        }

        var requestId = Guid.NewGuid().ToString("N")[..8];   // changes on every attempt: the carrier cannot recognise a repeat
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(timeoutMs);

        using var request = new HttpRequestMessage(HttpMethod.Post, "/labels")
        {
            Content = JsonContent.Create(new CreateLabelRequest(command.OrderId))
        };
        request.Headers.Add(LabDefaults.RequestIdHeader, requestId);

        Log(LogLevel.Information, "carrier-request", "info",
            $"CARRIER   POST /labels order={command.OrderId} request={requestId} (will wait {timeoutMs} ms)", decision);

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
            Log(LogLevel.Error, "carrier-failed", "error",
                $"CARRIER   failed: {failure}. Abandoning the message so it is retried.", decision);
            await actions.AbandonMessageAsync(message, cancellationToken: cancellationToken);
            return;
        }

        await RecordLabelAsync(container, partitionKey, command.OrderId, label.LabelId, cancellationToken);
        Log(LogLevel.Information, "carrier-ok", "ok", $"CARRIER   201 Created label={label.LabelId} (recorded on the order)", decision, label.LabelId);

        // --- Step 3: settle. ---
        await CompleteAsync();

        async Task CompleteAsync()
        {
            await actions.CompleteMessageAsync(message, cancellationToken);
            Log(LogLevel.Information, "settled", "ok", $"SETTLED   op={command.OperationId} message completed", decision);
        }
    }

    /// <summary>Writes the label onto the order. Not a business transition, so the version does not change.</summary>
    private static async Task RecordLabelAsync(Container container, PartitionKey partitionKey, string orderId, string labelId, CancellationToken cancellationToken)
    {
        for (var attempt = 1; ; attempt++)
        {
            var read = await container.ReadItemAsync<OrderDocument>(orderId, partitionKey, cancellationToken: cancellationToken);
            var order = read.Resource;
            order.LabelId = labelId;
            order.UpdatedAt = DateTimeOffset.UtcNow;
            try
            {
                await container.ReplaceItemAsync(order, order.Id, partitionKey,
                    new ItemRequestOptions { IfMatchEtag = read.ETag }, cancellationToken);
                return;
            }
            catch (CosmosException ex) when (ex.StatusCode == System.Net.HttpStatusCode.PreconditionFailed && attempt < 5)
            {
                // The order changed between the read and the write. Read it again.
            }
        }
    }

    private static string Short(string id) => id.Length > 8 ? id[..8] : id;
}
