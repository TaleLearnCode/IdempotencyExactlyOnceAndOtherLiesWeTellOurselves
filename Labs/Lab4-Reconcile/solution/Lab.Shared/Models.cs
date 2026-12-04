using System.Text.Json.Serialization;

namespace Lab.Shared;

/// <summary>Names shared by the Function app, the mock carrier and the web client.</summary>
public static class LabDefaults
{
    public const string OrderId = "NS-10482";

    /// <summary>The version the order is at after Reset. Every accepted business transition adds one.</summary>
    public const int InitialVersion = 3;

    /// <summary>The real operation: ship order NS-10482, decided against order version 3. Stable across every retry.</summary>
    public const string OperationId = "Ship:NS-10482:v3";

    /// <summary>An old operation, decided against order version 2. It must be refused.</summary>
    public const string StaleOperationId = "Ship:NS-10482:v2";

    /// <summary>The order version the Lab 4 incident is seeded at: the damage from v0 already happened.</summary>
    public const int IncidentVersion = 7;

    /// <summary>Service Bus application property that asks the handler to misbehave on purpose.</summary>
    public const string FaultPropertyName = "lab.fault";

    /// <summary>Fault: the handler commits its decision, then abandons the message (the message comes back).</summary>
    public const string PostCommitAbandon = "PostCommitAbandon";

    /// <summary>Carrier fault: commit the label, then hold the response back past the caller's timeout.</summary>
    public const string CommitThenDelay = "CommitThenDelay";

    /// <summary>Per-attempt identity, for the logs only. The carrier does NOT use it to de-duplicate.</summary>
    public const string RequestIdHeader = "X-Request-Id";

    /// <summary>The operation identity the carrier DOES use to de-duplicate (Lab 3).</summary>
    public const string IdempotencyKeyHeader = "Idempotency-Key";

    /// <summary>Set by the carrier when it returns a label it created earlier for the same Idempotency-Key.</summary>
    public const string ReplayedHeader = "Idempotent-Replayed";
}

/// <summary>
/// The business command sent over Service Bus. Compared with v0 it carries the two things the decision needs:
/// <c>OperationId</c> (which logical intention this is, stable across retries, redeliveries and replays) and
/// <c>ExpectedVersion</c> (which state transition the sender believes it is making).
/// </summary>
public sealed record ShipOrderCommand(string OrderId, string OperationId, int ExpectedVersion, int Quantity);

/// <summary>Northstar asks the carrier to create a shipping label for an order.</summary>
public sealed record CreateLabelRequest(string OrderId);

/// <summary>A shipping label as the carrier records it.</summary>
public sealed class Label
{
    public string LabelId { get; set; } = string.Empty;
    public string OrderId { get; set; } = string.Empty;
    public string? RequestId { get; set; }
    public string? IdempotencyKey { get; set; }
    public string Status { get; set; } = "Active";             // Active | Cancelled
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.Now;
    public DateTimeOffset? CancelledAt { get; set; }
}

// ---------------------------------------------------------------------------------------------------------------
// Cosmos DB documents. All of them live in the order's logical partition (partition key /orderId), which is what lets
// one transactional batch commit the order, the inbox record, the outbox record and the audit entry together.
// ---------------------------------------------------------------------------------------------------------------

/// <summary>The order: the business state, with a version that every accepted transition bumps.</summary>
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
/// The inbox: one record per operation the order has decided on. Its id is derived from the operation ID, so creating it
/// a second time conflicts. That conflict inside the transactional batch is what makes the claim atomic.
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

/// <summary>
/// The outbox: "this must happen next". Written in the same commit as the decision, so the intention to call the carrier
/// can never be lost and never be recorded without the decision. The outbox relay publishes it.
/// </summary>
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
    public bool Replayed { get; set; }                        // the carrier answered Idempotent-Replayed: it recognised the key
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

/// <summary>
/// The durable record of a repair (Lab 4). Its id is the stable RepairId, so committing the same repair twice conflicts:
/// a retried repair is recognised and changes nothing. Status says how far it got: Committed (Northstar side done) or
/// Completed (carrier side done too), so a repair that crashed halfway can be resumed.
/// </summary>
public sealed class RepairRecord
{
    public string Id { get; set; } = string.Empty;           // the RepairId, e.g. repair:NS-10482:001
    public string OrderId { get; set; } = string.Empty;
    public string Type { get; set; } = "repair";
    public string RepairId { get; set; } = string.Empty;
    public int ExpectedVersion { get; set; }
    public int VersionAfter { get; set; }
    public int ReleasedUnits { get; set; }
    public string? PreserveLabelId { get; set; }
    public List<string> CancelLabelIds { get; set; } = new();
    public string Reason { get; set; } = string.Empty;
    public string Status { get; set; } = "Committed";         // Committed | Completed
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? CompletedAt { get; set; }

    [JsonPropertyName("_etag"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ETag { get; set; }
}

/// <summary>One audit entry per repair action, so the system can explain what it did and why.</summary>
public sealed class RepairAuditRecord
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string OrderId { get; set; } = string.Empty;
    public string Type { get; set; } = "repair-audit";
    public string Action { get; set; } = string.Empty;        // REPAIR_COMMITTED | LABEL_CANCELLED | REPAIR_COMPLETED | REPAIR_REJECTED_STALE
    public string Detail { get; set; } = string.Empty;
    public string? RepairId { get; set; }
    public int VersionBefore { get; set; }
    public int VersionAfter { get; set; }
    public DateTimeOffset At { get; set; } = DateTimeOffset.UtcNow;
}

/// <summary>
/// One line of the live feed shown in the web client's terminal. The Function app, the carrier and the web client all emit these.
/// </summary>
public sealed record LabEvent
{
    public string Source { get; init; } = "function";   // operator | function | relay | reconciler | carrier | system
    public string Level { get; init; } = "info";        // info | warn | error | ok
    public string Kind { get; init; } = "info";
    public string Text { get; init; } = string.Empty;
    public string? OperationId { get; init; }
    public string? MessageId { get; init; }
    public int? DeliveryCount { get; init; }
    public int? VersionBefore { get; init; }
    public int? VersionAfter { get; init; }
    public string? LabelId { get; init; }
    public string? InvocationId { get; init; }
    public DateTimeOffset At { get; init; } = DateTimeOffset.Now;
}
