namespace Demo1.Shared;

/// <summary>Names shared by the Function app and the operator console.</summary>
public static class DemoDefaults
{
    public const string OrderId = "NS-10482";
    public const string FaultPropertyName = "demo.fault";
    public const string PostCommitAbandon = "PostCommitAbandon";
}

/// <summary>The business command sent over Service Bus: reserve inventory for an order.</summary>
public sealed record ReserveCommand(string OrderId, int Quantity);

/// <summary>
/// The Cosmos DB document for one order (container partition key: /orderId).
/// Deliberately minimal: Demo 1 only needs to show reserved quantity and each delivery attempt.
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
/// One line of the live feed shown in the web client's terminal. The Function app and the web client both emit these.
/// Kind drives the animation: sent, sent-fault, received, committed, injected, settled, reset-done, info, error.
/// </summary>
public sealed record DemoEvent
{
    public string Source { get; init; } = "function";   // operator | function | system
    public string Level { get; init; } = "info";        // info | warn | error | ok
    public string Kind { get; init; } = "info";
    public string Text { get; init; } = string.Empty;
    public int? DeliveryCount { get; init; }
    public int? Reserved { get; init; }
    public string? InvocationId { get; init; }
    public string? MessageId { get; init; }
    public DateTimeOffset At { get; init; } = DateTimeOffset.Now;
}
