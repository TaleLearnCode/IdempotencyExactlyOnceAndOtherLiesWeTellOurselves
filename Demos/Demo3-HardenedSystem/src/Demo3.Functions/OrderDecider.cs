using System.Net;
using Demo3.Shared;
using Microsoft.Azure.Cosmos;

namespace Demo3.Functions;

/// <summary>The business decision for one command.</summary>
public sealed record Decision(string Outcome, int VersionBefore, int VersionAfter, int Reserved);

public static class Outcomes
{
    public const string Accepted = "ACCEPTED";
    public const string Duplicate = "DUPLICATE";
    public const string RejectedStale = "REJECTED_STALE";
}

/// <summary>
/// THE HARDENED DECISION. One question, answered atomically:
/// "Can this business transition happen?"
///
///   1. Have we already decided this operation ID?                -> DUPLICATE (change nothing)
///   2. Is the order at the version this command expects?         -> otherwise REJECTED_STALE (change nothing)
///   3. Otherwise commit, in ONE transactional batch in the order's partition:
///        the order (version + 1, reservation applied, guarded by its ETag),
///        the inbox record (id derived from the operation ID: a second create conflicts),
///        the outbox record (the carrier call that must happen next),
///        and the audit entry.
///
/// Steps 1 and 2 are only a fast path. The atomic batch is the real guard: if two workers race, exactly one batch commits
/// and the other gets a conflict or a failed ETag precondition, re-reads, and lands on DUPLICATE or REJECTED_STALE.
/// Service Bus and the carrier are NOT in this transaction. That boundary is the whole point of the outbox.
/// </summary>
public sealed class OrderDecider(CosmosClient cosmos)
{
    private const int MaxAttempts = 5;

    public async Task<Decision> DecideAsync(
        ShipCommand command, string messageId, int deliveryCount, string invocationId, CancellationToken cancellationToken)
    {
        var container = cosmos.GetContainer(
            Environment.GetEnvironmentVariable("CosmosDatabase") ?? "demo3",
            Environment.GetEnvironmentVariable("CosmosContainer") ?? "order-workflow");
        var partitionKey = new PartitionKey(command.OrderId);

        for (var attempt = 1; attempt <= MaxAttempts; attempt++)
        {
            var order = (await container.ReadItemAsync<OrderDocument>(command.OrderId, partitionKey, cancellationToken: cancellationToken)).Resource;
            var versionBefore = order.Version;

            // 1. Already decided? Then this is a duplicate, whatever transport message carried it.
            if (await TryReadInboxAsync(container, command.OperationId, partitionKey, cancellationToken) is not null)
            {
                await container.CreateItemAsync(
                    Audit(command, Outcomes.Duplicate, messageId, deliveryCount, invocationId, versionBefore, versionBefore),
                    partitionKey, cancellationToken: cancellationToken);
                return new Decision(Outcomes.Duplicate, versionBefore, versionBefore, order.Reserved);
            }

            // 2. Is the order where this command thinks it is?
            var stale = command.ExpectedVersion != versionBefore;
            var outcome = stale ? Outcomes.RejectedStale : Outcomes.Accepted;
            var etag = order.ETag;
            var versionAfter = stale ? versionBefore : versionBefore + 1;

            var batch = container.CreateTransactionalBatch(partitionKey);

            if (!stale)
            {
                order.Reserved += command.Quantity;
                order.Version = versionAfter;
                order.UpdatedAt = DateTimeOffset.UtcNow;
                batch.ReplaceItem(order.Id, order, new TransactionalBatchItemRequestOptions { IfMatchEtag = etag });
                batch.CreateItem(new OutboxRecord
                {
                    Id = $"outbox:{command.OperationId}",
                    OrderId = command.OrderId,
                    OperationId = command.OperationId
                });
            }

            batch.CreateItem(new InboxRecord
            {
                Id = $"inbox:{command.OperationId}",
                OrderId = command.OrderId,
                OperationId = command.OperationId,
                Outcome = outcome,
                MessageId = messageId,
                ExpectedVersion = command.ExpectedVersion,
                VersionBefore = versionBefore,
                VersionAfter = versionAfter
            });
            batch.CreateItem(Audit(command, outcome, messageId, deliveryCount, invocationId, versionBefore, versionAfter));

            using var response = await batch.ExecuteAsync(cancellationToken);
            if (response.IsSuccessStatusCode)
            {
                return new Decision(outcome, versionBefore, versionAfter, order.Reserved);
            }

            if (response.StatusCode is HttpStatusCode.Conflict or HttpStatusCode.PreconditionFailed)
            {
                // Somebody else decided first (inbox already exists, or the order moved). Re-read and re-evaluate.
                continue;
            }

            throw new InvalidOperationException($"The atomic commit failed: {(int)response.StatusCode} {response.ErrorMessage}");
        }

        throw new InvalidOperationException($"Could not reach a decision for {command.OperationId} after {MaxAttempts} attempts.");
    }

    private static AuditRecord Audit(ShipCommand command, string decision, string messageId, int deliveryCount, string invocationId, int before, int after) => new()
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

    private static async Task<InboxRecord?> TryReadInboxAsync(Container container, string operationId, PartitionKey partitionKey, CancellationToken cancellationToken)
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
