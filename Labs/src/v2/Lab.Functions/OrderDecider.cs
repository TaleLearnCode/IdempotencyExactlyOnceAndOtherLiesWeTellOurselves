using System.Net;
using Lab.Shared;
using Microsoft.Azure.Cosmos;

namespace Lab.Functions;

/// <summary>The business decision for one command, and the order as it stands after it.</summary>
public sealed record Decision(string Outcome, int VersionBefore, int VersionAfter, OrderDocument Order);

public static class Outcomes
{
    public const string Accepted = "ACCEPTED";
    public const string Duplicate = "DUPLICATE";
    public const string RejectedStale = "REJECTED_STALE";
}

/// <summary>
/// THE DECISION (from Lab 2), now with the outbox (Lab 3). One question, answered atomically:
/// "Can this business transition happen?"
///
///   1. Have we already decided this operation ID?             -> DUPLICATE (change nothing)
///   2. Is the order at the version this command expects?      -> otherwise REJECTED_STALE (change nothing)
///   3. Otherwise commit, in ONE transactional batch in the order's partition:
///        the order (version + 1, reservation applied, guarded by its ETag),
///        the inbox record (its id is derived from the operation ID, so a second create conflicts),
///        the outbox record (LAB 3: the carrier call that must happen next),
///        and the audit entry.
///
/// Service Bus and the carrier are NOT in this transaction. That boundary is the whole point of the outbox: the decision
/// and the intention to call the carrier are committed together, and <see cref="OutboxRelay"/> carries out the call.
/// </summary>
public sealed class OrderDecider(CosmosClient cosmos)
{
    private const int MaxAttempts = 5;

    public async Task<Decision> DecideAsync(
        ShipOrderCommand command, string messageId, int deliveryCount, string invocationId, CancellationToken cancellationToken)
    {
        var container = cosmos.GetContainer(
            Environment.GetEnvironmentVariable("CosmosDatabase") ?? "lab",
            Environment.GetEnvironmentVariable("CosmosContainer") ?? "order-workflow");
        var partitionKey = new PartitionKey(command.OrderId);

        for (var attempt = 1; attempt <= MaxAttempts; attempt++)
        {
            var read = await container.ReadItemAsync<OrderDocument>(command.OrderId, partitionKey, cancellationToken: cancellationToken);
            var order = read.Resource;
            var versionBefore = order.Version;

            if (await TryReadInboxAsync(container, command.OperationId, partitionKey, cancellationToken) is not null)
            {
                await container.CreateItemAsync(
                    Audit(command, Outcomes.Duplicate, messageId, deliveryCount, invocationId, versionBefore, versionBefore),
                    partitionKey, cancellationToken: cancellationToken);
                return new Decision(Outcomes.Duplicate, versionBefore, versionBefore, order);
            }

            var stale = command.ExpectedVersion != versionBefore;

            var outcome = stale ? Outcomes.RejectedStale : Outcomes.Accepted;
            var versionAfter = stale ? versionBefore : versionBefore + 1;

            var batch = container.CreateTransactionalBatch(partitionKey);

            if (!stale)
            {
                order.Reserved += command.Quantity;
                order.Version = versionAfter;
                order.UpdatedAt = DateTimeOffset.UtcNow;
                batch.ReplaceItem(order.Id, order, new TransactionalBatchItemRequestOptions { IfMatchEtag = read.ETag });

                // LAB: begin 3.1 Record the carrier call that must happen next: an outbox record, in this same batch.
                batch.CreateItem(new OutboxRecord
                {
                    Id = $"outbox:{command.OperationId}",
                    OrderId = command.OrderId,
                    OperationId = command.OperationId
                });
                // LAB: end
            }

            batch.CreateItem(Inbox(command, outcome, messageId, versionBefore, versionAfter));
            batch.CreateItem(Audit(command, outcome, messageId, deliveryCount, invocationId, versionBefore, versionAfter));

            using var response = await batch.ExecuteAsync(cancellationToken);
            if (response.IsSuccessStatusCode)
            {
                return new Decision(outcome, versionBefore, versionAfter, order);
            }

            if (response.StatusCode is HttpStatusCode.Conflict or HttpStatusCode.PreconditionFailed)
            {
                // Somebody else decided first (the inbox record exists, or the order moved). Re-read and decide again.
                continue;
            }

            throw new InvalidOperationException($"The atomic commit failed: {(int)response.StatusCode} {response.ErrorMessage}");
        }

        throw new InvalidOperationException($"Could not reach a decision for {command.OperationId} after {MaxAttempts} attempts.");
    }

    // The inbox record remembers that this operation has been decided. Its id comes from the operation ID, so creating it
    // a second time for the same operation fails with 409 Conflict: that is what makes the batch a guard.
    private static InboxRecord Inbox(ShipOrderCommand command, string outcome, string messageId, int before, int after) => new()
    {
        Id = $"inbox:{command.OperationId}",
        OrderId = command.OrderId,
        OperationId = command.OperationId,
        Outcome = outcome,
        MessageId = messageId,
        ExpectedVersion = command.ExpectedVersion,
        VersionBefore = before,
        VersionAfter = after
    };

    private static AuditRecord Audit(
        ShipOrderCommand command, string decision, string messageId, int deliveryCount, string invocationId, int before, int after) => new()
    {
        OrderId = command.OrderId,
        Decision = decision,
        OperationId = command.OperationId,
        MessageId = messageId,
        DeliveryCount = deliveryCount,
        InvocationId = invocationId,
        VersionBefore = before,
        VersionAfter = after
    };

    private static async Task<InboxRecord?> TryReadInboxAsync(
        Container container, string operationId, PartitionKey partitionKey, CancellationToken cancellationToken)
    {
        try
        {
            return (await container.ReadItemAsync<InboxRecord>($"inbox:{operationId}", partitionKey, cancellationToken: cancellationToken)).Resource;
        }
        catch (CosmosException ex) when (ex.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }
    }
}
