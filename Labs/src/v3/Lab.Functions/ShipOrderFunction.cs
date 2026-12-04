using Azure.Messaging.ServiceBus;
using Lab.Shared;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Extensions.Logging;

namespace Lab.Functions;

/// <summary>
/// THE HANDLER (version v2). The same trigger and the same injectable failure as before, and the decision still goes
/// through <see cref="OrderDecider"/>. What changed: the handler no longer calls the carrier. The decision commits an
/// outbox record ("a label must be created for this operation"), and <see cref="OutboxRelay"/> makes that call, with an
/// Idempotency-Key, as many times as it takes. The handler's only job is to decide and settle.
/// </summary>
public sealed class ShipOrderFunction(OrderDecider decider, LabEventSink sink, ILogger<ShipOrderFunction> logger)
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

        void Log(LogLevel level, string kind, string eventLevel, string text, Decision? d = null)
        {
            logger.Log(level, "{Line}", text);
            sink.Emit(new LabEvent
            {
                Source = "function",
                Kind = kind,
                Level = eventLevel,
                Text = text,
                OperationId = command.OperationId,
                MessageId = message.MessageId,
                DeliveryCount = message.DeliveryCount,
                VersionBefore = d?.VersionBefore,
                VersionAfter = d?.VersionAfter,
                InvocationId = context.InvocationId,
                At = DateTimeOffset.Now
            });
        }

        Log(LogLevel.Information, "received", "info",
            $"RECEIVED  op={command.OperationId} expectedVersion={command.ExpectedVersion} deliveryCount={message.DeliveryCount} " +
            $"invocation={Short(context.InvocationId)} messageId={Short(message.MessageId)}");

        var decision = await decider.DecideAsync(command, message.MessageId, message.DeliveryCount, context.InvocationId, cancellationToken);

        switch (decision.Outcome)
        {
            case Outcomes.Accepted:
                Log(LogLevel.Warning, "accepted", "warn",
                    $"ACCEPTED  op={command.OperationId} order v{decision.VersionBefore} -> v{decision.VersionAfter} " +
                    $"reserved={decision.Order.Reserved} (order + inbox + audit in one commit)", decision);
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

        // Failure window: the decision is committed, but Service Bus never hears about it. Fires on the first delivery only.
        if (requestedFault == LabDefaults.PostCommitAbandon && message.DeliveryCount == 1 && decision.Outcome == Outcomes.Accepted)
        {
            Log(LogLevel.Error, "injected", "error",
                $"INJECTED  {LabDefaults.PostCommitAbandon}: abandoning the message after the commit. Service Bus will redeliver it.", decision);
            await actions.AbandonMessageAsync(message, cancellationToken: cancellationToken);
            return;
        }

        // No carrier call here: if the decision was accepted, its outbox record is already committed and the relay takes over.
        await actions.CompleteMessageAsync(message, cancellationToken);
        Log(LogLevel.Information, "settled", "ok", $"SETTLED   op={command.OperationId} message completed", decision);
    }

    private static string Short(string id) => id.Length > 8 ? id[..8] : id;
}
