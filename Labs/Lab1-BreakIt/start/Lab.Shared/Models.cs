namespace Lab.Shared;

/// <summary>Names shared by the Function app, the mock carrier and the web client.</summary>
public static class LabDefaults
{
    public const string OrderId = "NS-10482";

    /// <summary>Service Bus application property that asks the handler to misbehave on purpose.</summary>
    public const string FaultPropertyName = "lab.fault";

    /// <summary>Fault 1: the handler commits the reservation, then abandons the message (the message comes back).</summary>
    public const string PostCommitAbandon = "PostCommitAbandon";

    /// <summary>Fault 2: the carrier commits the label, then holds the response back past our timeout (the carrier already did it).</summary>
    public const string CarrierCommitThenDelay = "CarrierCommitThenDelay";

    /// <summary>HTTP header that asks the carrier to misbehave on purpose.</summary>
    public const string CarrierFaultHeader = "X-Lab-Fault";

    /// <summary>The value of <see cref="CarrierFaultHeader"/> that makes the carrier commit, then stall.</summary>
    public const string CommitThenDelay = "CommitThenDelay";

    /// <summary>Per-attempt identity, for the logs only. The v0 carrier does NOT use it to de-duplicate.</summary>
    public const string RequestIdHeader = "X-Request-Id";
}

/// <summary>The business command sent over Service Bus: reserve stock for an order and ship it.</summary>
public sealed record ShipOrderCommand(string OrderId, int Quantity);

/// <summary>Northstar asks the carrier to create a shipping label for an order.</summary>
public sealed record CreateLabelRequest(string OrderId);

/// <summary>A shipping label as the carrier records it.</summary>
public sealed record Label(string LabelId, string OrderId, string RequestId, DateTimeOffset CreatedAt);

/// <summary>
/// The Cosmos DB document for one order (container partition key: /orderId).
/// Deliberately minimal: the labs only need the reserved quantity and every delivery attempt.
/// </summary>
public sealed class OrderDocument
{
    public string Id { get; set; } = string.Empty;
    public string OrderId { get; set; } = string.Empty;
    public int Requested { get; set; }
    public int Reserved { get; set; }

    /// <summary>Faults already injected for this order, so each fires only once.</summary>
    public List<string> FaultsFired { get; set; } = new();

    /// <summary>One entry per delivery of the message that reached the handler.</summary>
    public List<AttemptRecord> Attempts { get; set; } = new();

    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
}

public sealed class AttemptRecord
{
    public int DeliveryCount { get; set; }
    public string InvocationId { get; set; } = string.Empty;
    public string MessageId { get; set; } = string.Empty;
    public DateTimeOffset At { get; set; }
    public string Outcome { get; set; } = string.Empty;
}

/// <summary>
/// One line of the live feed shown in the web client's terminal. The Function app, the carrier and the web client all emit these.
/// </summary>
public sealed record LabEvent
{
    public string Source { get; init; } = "function";   // operator | function | carrier | system
    public string Level { get; init; } = "info";        // info | warn | error | ok
    public string Kind { get; init; } = "info";
    public string Text { get; init; } = string.Empty;
    public int? DeliveryCount { get; init; }
    public int? Reserved { get; init; }
    public string? LabelId { get; init; }
    public string? InvocationId { get; init; }
    public string? MessageId { get; init; }
    public DateTimeOffset At { get; init; } = DateTimeOffset.Now;
}
