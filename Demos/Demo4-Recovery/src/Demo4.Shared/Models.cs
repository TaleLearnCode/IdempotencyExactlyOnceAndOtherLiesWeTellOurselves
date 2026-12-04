using System.Text.Json.Serialization;

namespace Demo4.Shared;

/// <summary>Names and fixed values shared by every project in Demo 4.</summary>
public static class DemoDefaults
{
    public const string OrderId = "NS-10482";

    /// <summary>The order version the incident is seeded at (the damage already happened).</summary>
    public const int IncidentVersion = 7;

    public const string IdempotencyKeyHeader = "Idempotency-Key";
    public const string ReplayedHeader = "Idempotent-Replayed";
}

/// <summary>Northstar's view of the order: what was requested, what is reserved, and a version that every change bumps.</summary>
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
/// The durable record of a repair. Its id is the stable RepairId, so committing the same repair twice conflicts: a retried
/// repair is recognised and changes nothing. Status says how far it got: Committed (Northstar side done) or Completed
/// (carrier side done too), so a repair that crashed halfway can be resumed.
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
public sealed class AuditRecord
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string OrderId { get; set; } = string.Empty;
    public string Type { get; set; } = "audit";
    public string Action { get; set; } = string.Empty;        // REPAIR_COMMITTED | LABEL_CANCELLED | REPAIR_COMPLETED | REPAIR_REJECTED_STALE
    public string Detail { get; set; } = string.Empty;
    public string? RepairId { get; set; }
    public int VersionBefore { get; set; }
    public int VersionAfter { get; set; }
    public DateTimeOffset At { get; set; } = DateTimeOffset.UtcNow;
}

/// <summary>A shipping label as the carrier holds it.</summary>
public sealed class Label
{
    public string LabelId { get; set; } = string.Empty;
    public string OrderId { get; set; } = string.Empty;
    public string Status { get; set; } = "Active";            // Active | Cancelled
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.Now;
    public DateTimeOffset? CancelledAt { get; set; }
}

/// <summary>
/// One line of the live feed shown in the web client's terminal. The web client (reconciler and repair) and the carrier emit
/// these. Kind drives the animation: observe-northstar, observe-carrier, observe-expected, reconciled, planned, repair-start,
/// repair-committed, repair-duplicate, repair-stale, repair-crash, repair-resume, label-cancelled, repair-complete, info, error.
/// </summary>
public sealed record DemoEvent
{
    public string Source { get; init; } = "reconciler";   // operator | reconciler | carrier | system
    public string Level { get; init; } = "info";          // info | warn | error | ok
    public string Kind { get; init; } = "info";
    public string Text { get; init; } = string.Empty;
    public string? RepairId { get; init; }
    public string? LabelId { get; init; }
    public int? VersionBefore { get; init; }
    public int? VersionAfter { get; init; }
    public DateTimeOffset At { get; init; } = DateTimeOffset.Now;
}
