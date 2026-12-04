using System.Text.Json.Serialization;

namespace Demo3.Shared;

/// <summary>Names and fixed values shared by every project in Demo 3.</summary>
public static class DemoDefaults
{
    public const string OrderId = "NS-10482";
    public const int InitialVersion = 3;

    /// <summary>The "real" operation: ship order NS-10482 at order version 3.</summary>
    public const string OperationV3 = "Ship:NS-10482:v3";

    /// <summary>An old operation that was decided against order version 2.</summary>
    public const string OperationV2 = "Ship:NS-10482:v2";

    public const string FaultPropertyName = "demo.fault";
    public const string PostCommitAbandon = "PostCommitAbandon";

    public const string IdempotencyKeyHeader = "Idempotency-Key";
    public const string ReplayedHeader = "Idempotent-Replayed";
}

/// <summary>
/// The business command sent over Service Bus. It carries the three things the hardened design needs:
/// <c>OrderId</c> (which aggregate owns the state), <c>OperationId</c> (which logical intention this is, stable across
/// retries, redeliveries and replays) and <c>ExpectedVersion</c> (which state transition the sender believes it is making).
/// </summary>
public sealed record ShipCommand(string OrderId, string OperationId, int ExpectedVersion, int Quantity);

// ---------------------------------------------------------------------------------------------------------------
// Cosmos DB documents. All of them share the container's logical partition for one order (partition key /orderId),
// so one transactional batch can commit the order, the inbox record, the outbox record and the audit entry together.
// ---------------------------------------------------------------------------------------------------------------

/// <summary>The order aggregate: the business state, with a version that every accepted transition bumps.</summary>
public sealed class OrderDocument
{
    public string Id { get; set; } = string.Empty;
    public string OrderId { get; set; } = string.Empty;
    public string Type { get; set; } = "order";
    public int Requested { get; set; }
    public int Reserved { get; set; }
    public int Version { get; set; }
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;

    [JsonPropertyName("_etag"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ETag { get; set; }
}

/// <summary>
/// The inbox: one record per operation ID the order has decided on. Its id is derived from the operation ID, so creating
/// it a second time conflicts. That conflict inside the transactional batch is what makes the claim atomic.
/// </summary>
public sealed class InboxRecord
{
    public string Id { get; set; } = string.Empty;           // inbox:{operationId}
    public string OrderId { get; set; } = string.Empty;
    public string Type { get; set; } = "inbox";
    public string OperationId { get; set; } = string.Empty;
    public string Outcome { get; set; } = string.Empty;       // ACCEPTED | REJECTED_STALE
    public string MessageId { get; set; } = string.Empty;     // the transport message that first carried it
    public int ExpectedVersion { get; set; }
    public int VersionBefore { get; set; }
    public int VersionAfter { get; set; }
    public DateTimeOffset At { get; set; } = DateTimeOffset.UtcNow;
}

/// <summary>The outbox: "this must happen next". Written in the same commit as the state change; a relay publishes it.</summary>
public sealed class OutboxRecord
{
    public string Id { get; set; } = string.Empty;           // outbox:{operationId}
    public string OrderId { get; set; } = string.Empty;
    public string Type { get; set; } = "outbox";
    public string OperationId { get; set; } = string.Empty;
    public string Destination { get; set; } = "carrier: create label";
    public string Status { get; set; } = "Pending";           // Pending | Published
    public string? LabelId { get; set; }
    public int Attempts { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? PublishedAt { get; set; }

    [JsonPropertyName("_etag"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ETag { get; set; }
}

/// <summary>One audit entry per decision, including the ones that changed nothing.</summary>
public sealed class AuditRecord
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string OrderId { get; set; } = string.Empty;
    public string Type { get; set; } = "audit";
    public string Decision { get; set; } = string.Empty;      // ACCEPTED | DUPLICATE | REJECTED_STALE
    public string OperationId { get; set; } = string.Empty;
    public string MessageId { get; set; } = string.Empty;
    public int DeliveryCount { get; set; }
    public string InvocationId { get; set; } = string.Empty;
    public int VersionBefore { get; set; }
    public int VersionAfter { get; set; }
    public DateTimeOffset At { get; set; } = DateTimeOffset.UtcNow;
}

/// <summary>A shipping label as the carrier records it.</summary>
public sealed record Label(string LabelId, string OrderId, string IdempotencyKey, DateTimeOffset CreatedAt);

/// <summary>
/// One line of the live feed shown in the web client's terminal. The Function, the outbox relay, the carrier and the web
/// client all emit these. Kind drives the animation: sent, received, accepted, duplicate, stale, injected, settled,
/// relay-publish, relay-done, carrier-created, carrier-replayed, info, error.
/// </summary>
public sealed record DemoEvent
{
    public string Source { get; init; } = "function";   // operator | function | relay | carrier | system
    public string Level { get; init; } = "info";        // info | warn | error | ok
    public string Kind { get; init; } = "info";
    public string Text { get; init; } = string.Empty;
    public string? OperationId { get; init; }
    public string? MessageId { get; init; }
    public int? DeliveryCount { get; init; }
    public int? ExpectedVersion { get; init; }
    public int? VersionBefore { get; init; }
    public int? VersionAfter { get; init; }
    public string? LabelId { get; init; }
    public DateTimeOffset At { get; init; } = DateTimeOffset.Now;
}
