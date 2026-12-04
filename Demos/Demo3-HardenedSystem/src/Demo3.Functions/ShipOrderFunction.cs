using Azure.Messaging.ServiceBus;
using Demo3.Shared;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Extensions.Logging;

namespace Demo3.Functions;

/// <summary>
/// THE HARDENED HANDLER. The same Peek-Lock trigger and the same injectable failure as Demo 1, but the state change goes
/// through <see cref="OrderDecider"/>: operation identity, inbox, expected version and an outbox, committed atomically.
///
/// Redelivery, a second message carrying the same operation, and stale commands are all expected inputs here. None of them
/// can change the business state a second time.
/// </summary>
public sealed class ShipOrderFunction(OrderDecider decider, DemoEventSink sink, ILogger<ShipOrderFunction> logger)
{
    [Function("ShipOrder")]
    public async Task Run(
        [ServiceBusTrigger("%DemoQueue%", Connection = "ServiceBusConnection", AutoCompleteMessages = false)]
        ServiceBusReceivedMessage message,
        ServiceBusMessageActions actions,
        FunctionContext context,
        CancellationToken cancellationToken)
    {
        var command = message.Body.ToObjectFromJson<ShipCommand>()
            ?? throw new InvalidOperationException("Message body was not a ShipCommand.");

        var requestedFault = message.ApplicationProperties.TryGetValue(DemoDefaults.FaultPropertyName, out var value)
            ? value?.ToString()
            : null;

        void Emit(string kind, string level, string line, Decision? d = null) => sink.Emit(new DemoEvent
        {
            Source = "function",
            Kind = kind,
            Level = level,
            Text = line,
            OperationId = command.OperationId,
            MessageId = message.MessageId,
            DeliveryCount = message.DeliveryCount,
            ExpectedVersion = command.ExpectedVersion,
            VersionBefore = d?.VersionBefore,
            VersionAfter = d?.VersionAfter,
            At = DateTimeOffset.Now
        });

        var text = $"RECEIVED  op={command.OperationId} expectedVersion={command.ExpectedVersion} deliveryCount={message.DeliveryCount} " +
                   $"invocation={Short(context.InvocationId)} messageId={Short(message.MessageId)}";
        logger.LogInformation("{Line}", text);
        Emit("received", "info", text);

        var decision = await decider.DecideAsync(command, message.MessageId, message.DeliveryCount, context.InvocationId, cancellationToken);

        switch (decision.Outcome)
        {
            case Outcomes.Accepted:
                text = $"ACCEPTED  op={command.OperationId} inbox=ACCEPTED order v{decision.VersionBefore} -> v{decision.VersionAfter} " +
                       $"outbox=CREATED reserved={decision.Reserved} (one atomic commit)";
                logger.LogWarning("{Line}", text);
                Emit("accepted", "warn", text, decision);
                break;

            case Outcomes.Duplicate:
                text = $"DUPLICATE  op={command.OperationId} already in the inbox. No business mutation. order stays v{decision.VersionAfter}";
                logger.LogInformation("{Line}", text);
                Emit("duplicate", "info", text, decision);
                break;

            default:
                text = $"REJECTED_STALE  op={command.OperationId} expectedVersion={command.ExpectedVersion} actualVersion={decision.VersionBefore}. " +
                       "Stale transition refused. No business mutation.";
                logger.LogWarning("{Line}", text);
                Emit("stale", "warn", text, decision);
                break;
        }

        // Failure window, exactly as in Demo 1: state is committed, but Service Bus never hears about it.
        // Only the call that actually ACCEPTED the operation injects the fault; the redelivery is a DUPLICATE and settles normally.
        if (decision.Outcome == Outcomes.Accepted && requestedFault == DemoDefaults.PostCommitAbandon)
        {
            text = $"INJECTED  {DemoDefaults.PostCommitAbandon}: abandoning the message after the commit. Service Bus will redeliver it.";
            logger.LogError("{Line}", text);
            Emit("injected", "error", text, decision);
            await actions.AbandonMessageAsync(message, cancellationToken: cancellationToken);
            return;
        }

        await actions.CompleteMessageAsync(message, cancellationToken);
        text = $"SETTLED   op={command.OperationId} message completed";
        logger.LogInformation("{Line}", text);
        Emit("settled", "ok", text, decision);
    }

    private static string Short(string id) => id.Length > 8 ? id[..8] : id;
}
