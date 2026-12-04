namespace Demo4.Web;

/// <summary>One thing the reconciler found wrong.</summary>
public sealed record Finding(string Code, string Title, string Detail);

/// <summary>What the reconciler saw when it compared Northstar, the carrier and the expected state.</summary>
public sealed record ReconcileResult(
    string Status,                       // MISMATCH | CONSISTENT
    int OrderVersion,
    int Requested,
    int Reserved,
    int ExpectedReserved,
    int ActiveLabels,
    int ExpectedLabels,
    string[] ActiveLabelIds,
    List<Finding> Findings,
    DateTimeOffset At);

public sealed record PlanStep(string Id, string Title, string Detail);

/// <summary>A proposed repair. The RepairId is stable, so executing the same plan twice is a duplicate, not a second repair.</summary>
public sealed record RepairPlan(
    string RepairId,
    int ExpectedVersion,
    int VersionAfter,
    int ReleaseUnits,
    string? PreserveLabelId,
    List<string> CancelLabelIds,
    List<PlanStep> Steps);

public sealed record RepairOutcome(string Status, string Message);   // Completed | Duplicate | Resumed | Stale | Crashed | Error

public sealed class IdRow
{
    public string Id { get; set; } = string.Empty;
}
