using System.Net;
using System.Net.Http.Json;
using Lab.Shared;
using Microsoft.Azure.Cosmos;

namespace Lab.Web;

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

public sealed record RepairOutcome(string Status, string Message);   // Completed | Duplicate | Resumed | Stale | Error

/// <summary>
/// LAB 4: RECONCILE AND REPAIR. The recovery logic: reconcile (a read-only comparison), plan (propose a repair, change
/// nothing), repair (guarded, atomic, retry-safe).
///
/// The repair is two writes in two systems, so it is built to survive a crash or a retry between them:
///   1. In ONE Cosmos transaction (same partition): release the excess reservation, bump the order version (guarded by the
///      ETag and the expected version), and write the repair record (its id is the RepairId) and an audit entry.
///   2. Then ask the carrier to cancel the duplicate label (idempotent), and mark the repair record Completed.
/// A retried repair finds its record: Completed means nothing to do, Committed means finish step 2 only.
/// </summary>
public sealed class Reconciler(CosmosClient cosmos, HttpClient carrier, EventHub hub, IConfiguration config)
{
    private static readonly PartitionKey Pk = new(LabDefaults.OrderId);
    private readonly string _database = config["Cosmos:Database"] ?? "lab";
    private readonly string _containerName = config["Cosmos:Container"] ?? "order-workflow";

    public ReconcileResult? Last { get; private set; }
    public RepairPlan? Plan { get; private set; }

    private Container Orders => cosmos.GetContainer(_database, _containerName);

    /// <summary>Forgets the last reconcile and plan (called on Reset and when the incident is seeded).</summary>
    public void Forget()
    {
        Last = null;
        Plan = null;
    }

    // ---------------------------------------------------------------- reconcile (read only)

    public async Task<ReconcileResult?> ReconcileAsync()
    {
        hub.Log("operator", "info", "reconcile", $"$ reconcile --order {LabDefaults.OrderId}");

        var (order, _) = await ReadOrderAsync();
        if (order is null)
        {
            hub.Log("system", "error", "error", "No order found. Press Reset or Seed incident first.");
            return null;
        }

        var labels = await GetLabelsAsync();
        var active = labels.Where(l => l.Status == "Active").OrderBy(l => l.LabelId, StringComparer.Ordinal).ToList();

        hub.Log("reconciler", "info", "observe-northstar",
            $"NORTHSTAR  order={order.OrderId} requested={order.Requested} reserved={order.Reserved} version={order.Version}",
            versionBefore: order.Version);
        hub.Log("reconciler", "info", "observe-carrier",
            $"CARRIER    labels: {(labels.Count == 0 ? "(none)" : string.Join(", ", labels.Select(l => $"{l.LabelId} {l.Status}")))}");
        hub.Log("reconciler", "info", "observe-expected", $"EXPECTED   reserved={order.Requested} active labels=1");

        var findings = new List<Finding>();
        if (order.Reserved != order.Requested)
        {
            findings.Add(new Finding("RESERVATION_MISMATCH", "Reservation does not match the request",
                $"Reserved {order.Reserved}, requested {order.Requested}: {order.Reserved - order.Requested:+#;-#} unit(s)."));
        }
        if (active.Count > 1)
        {
            findings.Add(new Finding("DUPLICATE_LABEL", "More than one active label",
                $"{active.Count} active labels ({string.Join(", ", active.Select(l => l.LabelId))}), expected 1."));
        }
        else if (active.Count == 0)
        {
            findings.Add(new Finding("MISSING_LABEL", "No active label",
                "The carrier holds no active label for this order. That needs a person: this lab does not repair it."));
        }

        Last = new ReconcileResult(
            findings.Count == 0 ? "CONSISTENT" : "MISMATCH",
            order.Version, order.Requested, order.Reserved, order.Requested,
            active.Count, 1, active.Select(l => l.LabelId).ToArray(), findings, DateTimeOffset.Now);

        if (findings.Count == 0)
            hub.Log("reconciler", "ok", "reconciled", "RESULT     CONSISTENT. Northstar, the carrier and the expected state agree.");
        else
            hub.Log("reconciler", "error", "reconciled",
                $"RESULT     MISMATCH. {findings.Count} finding(s): {string.Join("; ", findings.Select(f => f.Code))}");

        return Last;
    }

    // ---------------------------------------------------------------- plan (propose, change nothing)

    public async Task<RepairPlan?> PlanAsync()
    {
        hub.Log("operator", "info", "plan", "$ plan");

        if (Last is null || Last.Status != "MISMATCH")
        {
            hub.Log("system", "warn", "info", Last is null
                ? "Nothing to plan yet. Run Reconcile first."
                : "Nothing to plan: the last reconcile found no mismatch.");
            return null;
        }

        // The RepairId is numbered from the repairs already recorded, so a new plan gets a new identity, and executing
        // the SAME plan again reuses its identity.
        var repairs = await QueryAsync<RepairRecord>("repair");
        var repairId = $"repair:{LabDefaults.OrderId}:{repairs.Count + 1:000}";

        // LAB: begin 4.1 Work out the repair from the reconcile result: units to release, the label to keep, the labels to cancel.
        var release = Math.Max(0, Last.Reserved - Last.Requested);
        var preserve = Last.ActiveLabelIds.FirstOrDefault();
        var cancel = Last.ActiveLabelIds.Skip(1).ToList();
        // LAB: start
        //> var release = 0;
        //> string? preserve = null;
        //> var cancel = new List<string>();
        // LAB: end

        var steps = new List<PlanStep>();
        if (preserve is not null)
            steps.Add(new PlanStep("preserve", $"Preserve {preserve}", "Keep the earliest active label. It is the one the customer can already see."));
        foreach (var id in cancel)
            steps.Add(new PlanStep("cancel", $"Cancel duplicate {id}", "Idempotent carrier call. Cancelling twice changes nothing."));
        if (release > 0)
            steps.Add(new PlanStep("release", $"Release {release} excess unit(s)", $"Reserved {Last.Reserved} to {Last.Reserved - release}, in the same transaction as the version bump."));
        steps.Add(new PlanStep("audit", "Record the repair", $"Repair record {repairId} plus an audit entry, written atomically with the order."));

        Plan = new RepairPlan(repairId, Last.OrderVersion, Last.OrderVersion + 1, release, preserve, cancel, steps);

        hub.Log("reconciler", "info", "planned",
            $"PROPOSED   {repairId} guarded by expectedVersion={Plan.ExpectedVersion} (order moves v{Plan.ExpectedVersion} to v{Plan.VersionAfter})",
            versionBefore: Plan.ExpectedVersion, versionAfter: Plan.VersionAfter);
        foreach (var s in steps)
            hub.Log("reconciler", "info", "planned-step", $"           [ ] {s.Title}");

        return Plan;
    }

    // ---------------------------------------------------------------- repair (guarded, atomic, retry-safe)

    public async Task<RepairOutcome> RepairAsync(RepairPlan plan)
    {
        hub.Log("operator", "info", "repair-start",
            $"$ repair --id {plan.RepairId} --expected-version {plan.ExpectedVersion}",
            versionBefore: plan.ExpectedVersion);

        // LAB: begin 4.2 Has this repair been recorded already? Then this is a retry: report a duplicate, or resume it.
        var existing = await TryReadRepairAsync(plan.RepairId);
        if (existing is not null) return await DuplicateOrResumeAsync(existing);
        // LAB: end

        var read = await Orders.ReadItemAsync<OrderDocument>(LabDefaults.OrderId, Pk);
        var order = read.Resource;
        var before = order.Version;

        // LAB: begin 4.3 Refuse a plan made against an older version of the order: the world has moved since.
        if (order.Version != plan.ExpectedVersion)
            return await RejectStaleAsync(plan, order.Version);
        // LAB: end

        order.Reserved -= plan.ReleaseUnits;
        order.Version = before + 1;
        order.UpdatedAt = DateTimeOffset.UtcNow;

        // The repair record (its id IS the RepairId, so a second create conflicts) and its audit entry. Status "Committed"
        // means the Northstar side is done; it becomes "Completed" once the carrier side is done too.
        var record = new RepairRecord
        {
            Id = plan.RepairId, OrderId = LabDefaults.OrderId, RepairId = plan.RepairId,
            ExpectedVersion = before, VersionAfter = before + 1, ReleasedUnits = plan.ReleaseUnits,
            PreserveLabelId = plan.PreserveLabelId, CancelLabelIds = plan.CancelLabelIds,
            Reason = "Duplicate label and excess reservation after an unknown-outcome retry", Status = "Committed"
        };
        var audit = new RepairAuditRecord
        {
            OrderId = LabDefaults.OrderId, Action = "REPAIR_COMMITTED", RepairId = plan.RepairId,
            Detail = $"Released {plan.ReleaseUnits} unit(s); will cancel {(plan.CancelLabelIds.Count == 0 ? "no labels" : string.Join(", ", plan.CancelLabelIds))}; keep {plan.PreserveLabelId ?? "n/a"}.",
            VersionBefore = before, VersionAfter = before + 1
        };

        // LAB: begin 4.4 Commit the Northstar side atomically: order (guarded by its ETag) + repair record + audit, in one batch.
        var batch = Orders.CreateTransactionalBatch(Pk)
            .ReplaceItem(order.Id, order, new TransactionalBatchItemRequestOptions { IfMatchEtag = read.ETag })
            .CreateItem(record)
            .CreateItem(audit);

        using var response = await batch.ExecuteAsync();
        if (!response.IsSuccessStatusCode) return await RepairBatchFailedAsync(response, plan, before);

        hub.Log("reconciler", "warn", "repair-committed",
            $"COMMITTED  {plan.RepairId}: order v{before} to v{before + 1}, reserved {order.Reserved + plan.ReleaseUnits} to {order.Reserved}. " +
            "One transaction: order + repair record + audit.",
            versionBefore: before, versionAfter: before + 1);

        await CompleteCarrierSideAsync(record);
        return new RepairOutcome("Completed", "Repair completed.");
        // LAB: start
        //> // The naive repair: subtract and save, with no identity, no guard and no record. Then cancel the labels.
        //> await Orders.ReplaceItemAsync(order, order.Id, Pk);
        //> hub.Log("reconciler", "warn", "repair-committed",
        //>     $"REPAIRED   order v{before} to v{order.Version}, reserved {order.Reserved + plan.ReleaseUnits} to {order.Reserved} (no repair record).");
        //> await CancelLabelsAsync(plan.RepairId, plan.CancelLabelIds, order.Version);
        //> return new RepairOutcome("Completed", "Repair completed.");
        // LAB: end
    }

    // The batch failed as a whole, so nothing was written. Work out why from the operation that failed:
    //   [0] the order: 412 PreconditionFailed means it changed since we read it, so this plan is stale.
    //   [1] the repair record: 409 Conflict means another attempt recorded this RepairId first, so this is a retry.
    private async Task<RepairOutcome> RepairBatchFailedAsync(TransactionalBatchResponse response, RepairPlan plan, int before)
    {
        if (response[0].StatusCode == HttpStatusCode.PreconditionFailed)
        {
            var (current, _) = await ReadOrderAsync();
            return await RejectStaleAsync(plan, current?.Version ?? before);
        }
        if (response[1].StatusCode == HttpStatusCode.Conflict)
        {
            var raced = await TryReadRepairAsync(plan.RepairId);
            if (raced is not null) return await DuplicateOrResumeAsync(raced);
        }
        hub.Log("system", "error", "error", $"repair batch failed: {response.StatusCode} {response.ErrorMessage}");
        return new RepairOutcome("Error", response.ErrorMessage ?? response.StatusCode.ToString());
    }

    private async Task<RepairOutcome> DuplicateOrResumeAsync(RepairRecord existing)
    {
        if (existing.Status == "Completed")
        {
            hub.Log("reconciler", "ok", "repair-duplicate",
                $"DUPLICATE  {existing.RepairId} is already recorded as Completed. Nothing changed (order stays v{existing.VersionAfter}).",
                versionBefore: existing.VersionAfter, versionAfter: existing.VersionAfter);
            return new RepairOutcome("Duplicate", "Already applied. Nothing changed.");
        }

        hub.Log("reconciler", "warn", "repair-resume",
            $"RESUME     {existing.RepairId} is Committed but not Completed. The Northstar side is done; finishing the carrier side only.");
        await CompleteCarrierSideAsync(existing);
        return new RepairOutcome("Resumed", "Resumed and completed.");
    }

    private async Task<RepairOutcome> RejectStaleAsync(RepairPlan plan, int currentVersion)
    {
        hub.Log("reconciler", "error", "repair-stale",
            $"REJECTED   {plan.RepairId}: planned against v{plan.ExpectedVersion} but the order is v{currentVersion}. " +
            "The world moved. Reconcile again before repairing.",
            versionBefore: plan.ExpectedVersion, versionAfter: currentVersion);

        await Orders.CreateItemAsync(new RepairAuditRecord
        {
            OrderId = LabDefaults.OrderId, Action = "REPAIR_REJECTED_STALE", RepairId = plan.RepairId,
            Detail = $"Expected v{plan.ExpectedVersion}, found v{currentVersion}. Nothing changed.",
            VersionBefore = plan.ExpectedVersion, VersionAfter = currentVersion
        }, Pk);

        return new RepairOutcome("Stale", "Rejected: stale plan.");
    }

    private async Task CompleteCarrierSideAsync(RepairRecord record)
    {
        await CancelLabelsAsync(record.RepairId, record.CancelLabelIds, record.VersionAfter);

        var fresh = await Orders.ReadItemAsync<RepairRecord>(record.Id, Pk);
        var done = fresh.Resource;
        done.Status = "Completed";
        done.CompletedAt = DateTimeOffset.UtcNow;
        await Orders.ReplaceItemAsync(done, done.Id, Pk, new ItemRequestOptions { IfMatchEtag = fresh.ETag });

        await Orders.CreateItemAsync(new RepairAuditRecord
        {
            OrderId = LabDefaults.OrderId, Action = "REPAIR_COMPLETED", RepairId = record.RepairId,
            Detail = "Both sides repaired.", VersionBefore = record.VersionAfter, VersionAfter = record.VersionAfter
        }, Pk);

        hub.Log("reconciler", "ok", "repair-complete",
            $"COMPLETE   {record.RepairId}: Northstar and the carrier are repaired. Reconcile again to prove it.",
            versionAfter: record.VersionAfter);
    }

    /// <summary>Cancels labels at the carrier. Each call carries a key derived from the repair, and cancelling is idempotent.</summary>
    private async Task CancelLabelsAsync(string repairId, IEnumerable<string> labelIds, int version)
    {
        foreach (var labelId in labelIds)
        {
            var key = $"{repairId}:{labelId}";
            hub.Log("reconciler", "info", "carrier-call", $"CALL       POST /labels/{labelId}/cancel Idempotency-Key={key}", labelId: labelId);

            using var request = new HttpRequestMessage(HttpMethod.Post, $"/labels/{labelId}/cancel");
            request.Headers.Add(LabDefaults.IdempotencyKeyHeader, key);
            using var response = await carrier.SendAsync(request);
            response.EnsureSuccessStatusCode();

            await Orders.CreateItemAsync(new RepairAuditRecord
            {
                OrderId = LabDefaults.OrderId, Action = "LABEL_CANCELLED", RepairId = repairId,
                Detail = $"Carrier cancelled {labelId}.", VersionBefore = version, VersionAfter = version
            }, Pk);
        }
    }

    // ---------------------------------------------------------------- reads

    private async Task<(OrderDocument? Order, string? ETag)> ReadOrderAsync()
    {
        try
        {
            var r = await Orders.ReadItemAsync<OrderDocument>(LabDefaults.OrderId, Pk);
            return (r.Resource, r.ETag);
        }
        catch (CosmosException ex) when (ex.StatusCode == HttpStatusCode.NotFound)
        {
            return (null, null);
        }
    }

    private async Task<RepairRecord?> TryReadRepairAsync(string repairId)
    {
        try
        {
            return (await Orders.ReadItemAsync<RepairRecord>(repairId, Pk)).Resource;
        }
        catch (CosmosException ex) when (ex.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }
    }

    private async Task<List<Label>> GetLabelsAsync()
        => await carrier.GetFromJsonAsync<List<Label>>($"/labels?orderId={Uri.EscapeDataString(LabDefaults.OrderId)}", EventHub.Json)
           ?? new List<Label>();

    private async Task<List<T>> QueryAsync<T>(string type)
    {
        var results = new List<T>();
        var query = new QueryDefinition("SELECT * FROM c WHERE c.orderId = @o AND c.type = @t")
            .WithParameter("@o", LabDefaults.OrderId).WithParameter("@t", type);
        using var iterator = Orders.GetItemQueryIterator<T>(query, requestOptions: new QueryRequestOptions { PartitionKey = Pk });
        while (iterator.HasMoreResults) results.AddRange(await iterator.ReadNextAsync());
        return results;
    }
}
