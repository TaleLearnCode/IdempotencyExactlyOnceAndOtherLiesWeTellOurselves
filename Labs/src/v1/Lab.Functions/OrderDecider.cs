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
/// LAB 2: GIVE THE OPERATION AN IDENTITY. One question, answered atomically: "Can this business transition happen?"
///
///   1. Have we already decided this operation ID?             -> DUPLICATE (change nothing)
///   2. Is the order at the version this command expects?      -> otherwise REJECTED_STALE (change nothing)
///   3. Otherwise commit, in ONE transactional batch in the order's partition:
///        the order (version + 1, reservation applied, guarded by its ETag),
///        the inbox record (its id is derived from the operation ID, so a second create conflicts),
///        and the audit entry.
///
/// Steps 1 and 2 are only a fast path. The atomic batch is the real guard: if two workers race, exactly one batch commits
/// and the other gets a conflict or a failed ETag precondition, re-reads, and lands on DUPLICATE or REJECTED_STALE.
/// Service Bus and the carrier are NOT in this transaction.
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

            // LAB: begin 2.1 Has this operation already been decided? Look for its inbox record.
            if (await TryReadInboxAsync(container, command.OperationId, partitionKey, cancellationToken) is not null)
            {
                await container.CreateItemAsync(
                    Audit(command, Outcomes.Duplicate, messageId, deliveryCount, invocationId, versionBefore, versionBefore),
                    partitionKey, cancellationToken: cancellationToken);
                return new Decision(Outcomes.Duplicate, versionBefore, versionBefore, order);
            }
            // LAB: end

            // LAB: begin 2.2 Is the order at the version this command expects? If not, the command is stale.
            var stale = command.ExpectedVersion != versionBefore;
            // LAB: start
            //> var stale = false;
            // LAB: end

            var outcome = stale ? Outcomes.RejectedStale : Outcomes.Accepted;
            var versionAfter = stale ? versionBefore : versionBefore + 1;

            // LAB: begin 2.3 Commit the decision atomically: order (guarded by its ETag) + inbox record + audit, in one batch.
            var batch = container.CreateTransactionalBatch(partitionKey);

            if (!stale)
            {
                order.Reserved += command.Quantity;
                order.Version = versionAfter;
                order.UpdatedAt = DateTimeOffset.UtcNow;
                batch.ReplaceItem(order.Id, order, new TransactionalBatchItemRequestOptions { IfMatchEtag = read.ETag });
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
            // LAB: start
            //> // The naive write from v0: add to Reserved and save. No inbox record, no version guard, no audit.
            //> order.Reserved += command.Quantity;
            //> order.Version = versionAfter;
            //> order.UpdatedAt = DateTimeOffset.UtcNow;
            //> await container.ReplaceItemAsync(order, order.Id, partitionKey, cancellationToken: cancellationToken);
            //> return new Decision(outcome, versionBefore, versionAfter, order);
            // LAB: end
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
