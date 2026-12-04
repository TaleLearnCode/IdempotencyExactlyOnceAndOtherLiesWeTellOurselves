namespace Demo2.Shared;

/// <summary>Names shared by the mock carrier and the Northstar web client.</summary>
public static class DemoDefaults
{
    public const string OrderId = "NS-10482";

    /// <summary>Request header that asks the carrier to misbehave on purpose.</summary>
    public const string FaultHeader = "X-Demo-Fault";

    /// <summary>The carrier commits the label, then holds the response back longer than the client will wait.</summary>
    public const string CommitThenDelay = "CommitThenDelay";

    /// <summary>Per-attempt identity, for the logs only. The carrier does NOT use it to de-duplicate (that is Demo 3).</summary>
    public const string RequestIdHeader = "X-Request-Id";
}

/// <summary>Northstar asks the carrier to create a shipping label for an order.</summary>
public sealed record CreateLabelRequest(string OrderId);

/// <summary>A shipping label as the carrier records it.</summary>
public sealed record Label(string LabelId, string OrderId, string RequestId, DateTimeOffset CreatedAt);

/// <summary>
/// One line of the live feed shown in the web client's terminal. Both the carrier and the Northstar web client emit these.
/// Kind drives the animation: request, committed, stalling, timeout, retry-wait, response, responded, response-lost, reset-done, info, error.
/// </summary>
public sealed record DemoEvent
{
    public string Source { get; init; } = "carrier";    // operator | northstar | carrier | system
    public string Level { get; init; } = "info";        // info | warn | error | ok
    public string Kind { get; init; } = "info";
    public string Text { get; init; } = string.Empty;
    public int? Attempt { get; init; }
    public string? LabelId { get; init; }
    public int? Ms { get; init; }
    public DateTimeOffset At { get; init; } = DateTimeOffset.Now;
}
