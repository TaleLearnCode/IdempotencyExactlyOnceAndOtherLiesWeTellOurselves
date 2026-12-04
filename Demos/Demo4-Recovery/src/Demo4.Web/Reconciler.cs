using System.Net;
using System.Net.Http.Json;
using Demo4.Shared;
using Microsoft.Azure.Cosmos;

namespace Demo4.Web;

/// <summary>
/// The recovery logic: reconcile (read-only comparison), plan (propose a repair), repair (guarded, atomic, retry-safe).
///
/// The repair is two writes in two systems, so it is built to survive a crash between them:
///   1. In ONE Cosmos transaction (same partition): release the excess reservation, bump the order version (guarded by the
///      ETag and the expected version), write the repair record (its id is the RepairId) and an audit entry.
///   2. Then ask the carrier to cancel the duplicate label (idempotent), and mark the repair record Completed.
/// A retried repair finds its record: Completed means nothing to do, Committed means finish step 2.
/// </summary>
public sealed class Reconciler
{
    private readonly CosmosClient _cosmos;
    private readonly EventHub _hub;
    private readonly HttpClient _carrier;
    private readonly string _database;
    private readonly string _containerName;
    private static readonly PartitionKey Pk = new(DemoDefaults.OrderId);

    public ReconcileResult? Last { get; private set; }
    public RepairPlan? Plan { get; private set; }

    public Reconciler(CosmosClient cosmos, EventHub hub, IConfiguration config)
    {
        _cosmos = cosmos;
        _hub = hub;
        _database = config["Cosmos:Database"] ?? "demo4";
        _containerName = config["Cosmos:Container"] ?? "order-workflow";
        _carrier = new HttpClient
        {
            BaseAddress = new Uri((config["Carrier:BaseUrl"] ?? "http://localhost:7204").TrimEnd('/') + "/"),
            Timeout = TimeSpan.FromSeconds(5)
        };
    }

    private Container Orders => _cosmos.GetContainer(_database, _containerName);

    // ---------------------------------------------------------------- reset (seed the damaged state)

    public async Task ResetAsync()
    {
        _hub.Reset();
        Last = null;
        Plan = null;
        _hub.Log("operator", "info", "reset", "$ reset");

        await CosmosClientFactory.EnsureProvisionedAsync(_cosmos, _database, _containerName, "/orderId",
            s => _hub.Log("system", "info", "info", s));

        // Clear everything in the order's partition (order, repair records, audit entries).
        var ids = new List<string>();
        var query = new QueryDefinition("SELECT c.id FROM c WHERE c.orderId = @o").WithParameter("@o", DemoDefaults.OrderId);
        using (var iterator = Orders.GetItemQueryIterator<IdRow>(query, requestOptions: new QueryRequestOptions { PartitionKey = Pk }))
        {
            while (iterator.HasMoreResults)
                foreach (var row in await iterator.ReadNextAsync()) ids.Add(row.Id);
        }
        foreach (var id in ids) await Orders.DeleteItemAsync<object>(id, Pk);

        // The damage from the unknown-outcome incident: Requested 1 but Reserved 2, and two labels at the carrier.
        var order = new OrderDocument
        {
            Id = DemoDefaults.OrderId, OrderId = DemoDefaults.OrderId,
            Requested = 1, Reserved = 2, Version = DemoDefaults.IncidentVersion
        };
        await Orders.UpsertItemAsync(order, Pk);

        using (var r = await _carrier.PostAsync("admin/reset", null)) r.EnsureSuccessStatusCode();
        using (var r = await _carrier.PostAsync($"admin/seed?orderId={DemoDefaults.OrderId}&count=2", null)) r.EnsureSuccessStatusCode();

        _hub.Log("operator", "error", "reset-done",
            $"INCIDENT   order {order.OrderId} v{order.Version}: Requested=1, Reserved=2. Carrier holds L-901 and L-902. The damage is already done.",
            versionBefore: order.Version);
    }

    // ---------------------------------------------------------------- reconcile (read only)

    public async Task<ReconcileResult?> ReconcileAsync()
    {
        _hub.Log("operator", "info", "reconcile", $"$ reconcile --order {DemoDefaults.OrderId}");

        var (order, _) = await ReadOrderAsync();
        if (order is null)
        {
            _hub.Log("system", "error", "error", "No order found. Press Reset first.");
            return null;
        }

        var labels = await GetLabelsAsync();
        var active = labels.Where(l => l.Status == "Active").OrderBy(l => l.LabelId, StringComparer.Ordinal).ToList();

        _hub.Log("reconciler", "info", "observe-northstar",
            $"NORTHSTAR  order={order.OrderId} requested={order.Requested} reserved={order.Reserved} version={order.Version}",
            versionBefore: order.Version);
        _hub.Log("reconciler", "info", "observe-carrier",
            $"CARRIER    labels: {(labels.Count == 0 ? "(none)" : string.Join(", ", labels.Select(l => $"{l.LabelId} {l.Status}")))}");
        _hub.Log("reconciler", "info", "observe-expected",
            $"EXPECTED   reserved={order.Requested} active labels=1");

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
                "The carrier holds no active label for this order. Needs a person: this demo does not repair it."));
        }

        var result = new ReconcileResult(
            findings.Count == 0 ? "CONSISTENT" : "MISMATCH",
            order.Version, order.Requested, order.Reserved, order.Requested,
            active.Count, 1, active.Select(l => l.LabelId).ToArray(), findings, DateTimeOffset.Now);
        Last = result;

        if (findings.Count == 0)
        {
            _hub.Log("reconciler", "ok", "reconciled", "RESULT     CONSISTENT. Northstar, carrier and expected state agree.");
        }
        else
        {
            _hub.Log("reconciler", "error", "reconciled",
                $"RESULT     MISMATCH. {findings.Count} finding(s): {string.Join("; ", findings.Select(f => f.Code))}");
        }

        _hub.PublishState("reconcile", System.Text.Json.JsonSerializer.Serialize(result, EventHub.Json));
        return result;
    }

    // ---------------------------------------------------------------- plan (propose, change nothing)

    public async Task<RepairPlan?> PlanAsync()
    {
        _hub.Log("operator", "info", "plan", "$ plan");

        if (Last is null || Last.Status != "MISMATCH")
        {
            _hub.Log("system", "warn", "info", Last is null
                ? "Nothing to plan yet. Run Reconcile first."
                : "Nothing to plan: the last reconcile found no mismatch.");
            return null;
        }

        var repairs = await ListRepairsAsync();
        var number = repairs.Count + 1;
        var repairId = $"repair:{DemoDefaults.OrderId}:{number:000}";

        var release = Math.Max(0, Last.Reserved - Last.Requested);
        var preserve = Last.ActiveLabelIds.FirstOrDefault();
        var cancel = Last.ActiveLabelIds.Skip(1).ToList();

        var steps = new List<PlanStep>();
        if (preserve is not null)
            steps.Add(new PlanStep("preserve", $"Preserve {preserve}", "Keep the earliest active label. It is the one the customer can already see."));
        foreach (var id in cancel)
            steps.Add(new PlanStep("cancel", $"Cancel duplicate {id}", "Idempotent carrier call. Cancelling twice changes nothing."));
        if (release > 0)
            steps.Add(new PlanStep("release", $"Release {release} excess unit(s)", $"Reserved {Last.Reserved} to {Last.Requested}, in the same transaction as the version bump."));
        steps.Add(new PlanStep("audit", "Record the repair", $"Repair record {repairId} plus an audit entry, written atomically with the order."));

        Plan = new RepairPlan(repairId, Last.OrderVersion, Last.OrderVersion + 1, release, preserve, cancel, steps);

        _hub.Log("reconciler", "info", "planned",
            $"PROPOSED   {repairId} guarded by expectedVersion={Plan.ExpectedVersion} (order moves v{Plan.ExpectedVersion} to v{Plan.VersionAfter})",
            repairId: repairId, versionBefore: Plan.ExpectedVersion, versionAfter: Plan.VersionAfter);
        foreach (var s in steps)
            _hub.Log("reconciler", "info", "planned-step", $"           [ ] {s.Title}", repairId: repairId);

        _hub.PublishState("plan", System.Text.Json.JsonSerializer.Serialize(Plan, EventHub.Json));
        return Plan;
    }

    // ---------------------------------------------------------------- repair (guarded, atomic, retry-safe)

    public async Task<RepairOutcome> RepairAsync(RepairPlan plan, string? fault)
    {
        _hub.Log("operator", "info", "repair-start",
            $"$ repair --id {plan.RepairId} --expected-version {plan.ExpectedVersion}{(fault == "crash-after-commit" ? " --crash-after-commit" : "")}",
            repairId: plan.RepairId, versionBefore: plan.ExpectedVersion);

        // Has this repair been recorded already? Then it is a retry.
        var existing = await TryReadRepairAsync(plan.RepairId);
        if (existing is not null) return await DuplicateOrResumeAsync(existing);

        var read = await Orders.ReadItemAsync<OrderDocument>(DemoDefaults.OrderId, Pk);
        var order = read.Resource;

        if (order.Version != plan.ExpectedVersion)
            return await RejectStaleAsync(plan, order.Version);

        var before = order.Version;
        order.Reserved -= plan.ReleaseUnits;
        order.Version = before + 1;
        order.UpdatedAt = DateTimeOffset.UtcNow;

        var record = new RepairRecord
        {
            Id = plan.RepairId, OrderId = DemoDefaults.OrderId, RepairId = plan.RepairId,
            ExpectedVersion = before, VersionAfter = before + 1, ReleasedUnits = plan.ReleaseUnits,
            PreserveLabelId = plan.PreserveLabelId, CancelLabelIds = plan.CancelLabelIds,
            Reason = "Duplicate label and excess reservation after an unknown-outcome retry", Status = "Committed"
        };
        var audit = new AuditRecord
        {
            OrderId = DemoDefaults.OrderId, Action = "REPAIR_COMMITTED", RepairId = plan.RepairId,
            Detail = $"Released {plan.ReleaseUnits} unit(s); will cancel {(plan.CancelLabelIds.Count == 0 ? "no labels" : string.Join(", ", plan.CancelLabelIds))}; keep {plan.PreserveLabelId ?? "n/a"}.",
            VersionBefore = before, VersionAfter = before + 1
        };

        var batch = Orders.CreateTransactionalBatch(Pk)
            .ReplaceItem(order.Id, order, new TransactionalBatchItemRequestOptions { IfMatchEtag = read.ETag })
            .CreateItem(record)
            .CreateItem(audit);

        using var response = await batch.ExecuteAsync();
        if (!response.IsSuccessStatusCode)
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
            _hub.Log("system", "error", "error", $"repair batch failed: {response.StatusCode} {response.ErrorMessage}");
            return new RepairOutcome("Error", response.ErrorMessage ?? response.StatusCode.ToString());
        }

        _hub.Log("reconciler", "warn", "repair-committed",
            $"COMMITTED  {plan.RepairId}: order v{before} to v{before + 1}, reserved {order.Reserved + plan.ReleaseUnits} to {order.Reserved}. One transaction: order + repair record + audit.",
            repairId: plan.RepairId, versionBefore: before, versionAfter: before + 1);

        if (fault == "crash-after-commit")
        {
            _hub.Log("reconciler", "error", "repair-crash",
                $"CRASH      repairer died after the Northstar commit, before it called the carrier. {plan.CancelLabelIds.FirstOrDefault() ?? "The label"} is still Active.",
                repairId: plan.RepairId);
            return new RepairOutcome("Crashed", "Crashed after the Northstar commit.");
        }

        await CompleteCarrierSideAsync(record);
        return new RepairOutcome("Completed", "Repair completed.");
    }

    /// <summary>A repair planned against an old version (a person or process changed the order since). Must be refused.</summary>
    public async Task<RepairOutcome> StaleAttemptAsync()
    {
        var (order, _) = await ReadOrderAsync();
        if (order is null)
        {
            _hub.Log("system", "error", "error", "No order found. Press Reset first.");
            return new RepairOutcome("Error", "No order.");
        }
        if (order.Version == DemoDefaults.IncidentVersion)
        {
            _hub.Log("system", "warn", "info", "The order is still at the incident version, so this would not be stale. Apply the repair first.");
            return new RepairOutcome("Error", "Order not yet repaired.");
        }

        var repairs = await ListRepairsAsync();
        var stale = new RepairPlan(
            $"repair:{DemoDefaults.OrderId}:{repairs.Count + 1:000}",
            DemoDefaults.IncidentVersion, DemoDefaults.IncidentVersion + 1, 1, "L-901", new List<string> { "L-902" },
            new List<PlanStep>());
        _hub.Log("operator", "warn", "info",
            $"A second repairer arrives with an old plan: {stale.RepairId} expectedVersion={stale.ExpectedVersion}, but the order is now v{order.Version}.");
        return await RepairAsync(stale, null);
    }

    private async Task<RepairOutcome> DuplicateOrResumeAsync(RepairRecord existing)
    {
        if (existing.Status == "Completed")
        {
            _hub.Log("reconciler", "ok", "repair-duplicate",
                $"DUPLICATE  {existing.RepairId} is already recorded as Completed. Nothing changed (order stays v{existing.VersionAfter}).",
                repairId: existing.RepairId, versionBefore: existing.VersionAfter, versionAfter: existing.VersionAfter);
            return new RepairOutcome("Duplicate", "Already applied. Nothing changed.");
        }

        _hub.Log("reconciler", "warn", "repair-resume",
            $"RESUME     {existing.RepairId} is Committed but not Completed. Northstar side is done; finishing the carrier side only.",
            repairId: existing.RepairId);
        await CompleteCarrierSideAsync(existing);
        return new RepairOutcome("Resumed", "Resumed and completed.");
    }

    private async Task<RepairOutcome> RejectStaleAsync(RepairPlan plan, int currentVersion)
    {
        _hub.Log("reconciler", "error", "repair-stale",
            $"REJECTED   {plan.RepairId}: planned against v{plan.ExpectedVersion} but the order is v{currentVersion}. The world moved. Re-reconcile before repairing.",
            repairId: plan.RepairId, versionBefore: plan.ExpectedVersion, versionAfter: currentVersion);

        await Orders.CreateItemAsync(new AuditRecord
        {
            OrderId = DemoDefaults.OrderId, Action = "REPAIR_REJECTED_STALE", RepairId = plan.RepairId,
            Detail = $"Expected v{plan.ExpectedVersion}, found v{currentVersion}. Nothing changed.",
            VersionBefore = plan.ExpectedVersion, VersionAfter = currentVersion
        }, Pk);

        return new RepairOutcome("Stale", "Rejected: stale plan.");
    }

    private async Task CompleteCarrierSideAsync(RepairRecord record)
    {
        foreach (var labelId in record.CancelLabelIds)
        {
            var key = $"{record.RepairId}:{labelId}";
            _hub.Log("reconciler", "info", "carrier-call",
                $"CALL       POST /labels/{labelId}/cancel Idempotency-Key={key}", repairId: record.RepairId, labelId: labelId);

            using var request = new HttpRequestMessage(HttpMethod.Post, $"labels/{labelId}/cancel");
            request.Headers.Add(DemoDefaults.IdempotencyKeyHeader, key);
            using var response = await _carrier.SendAsync(request);
            response.EnsureSuccessStatusCode();

            await Orders.CreateItemAsync(new AuditRecord
            {
                OrderId = DemoDefaults.OrderId, Action = "LABEL_CANCELLED", RepairId = record.RepairId,
                Detail = $"Carrier cancelled {labelId}.", VersionBefore = record.VersionAfter, VersionAfter = record.VersionAfter
            }, Pk);
        }

        var fresh = await Orders.ReadItemAsync<RepairRecord>(record.Id, Pk);
        var done = fresh.Resource;
        done.Status = "Completed";
        done.CompletedAt = DateTimeOffset.Now;
        await Orders.ReplaceItemAsync(done, done.Id, Pk, new ItemRequestOptions { IfMatchEtag = fresh.ETag });

        await Orders.CreateItemAsync(new AuditRecord
        {
            OrderId = DemoDefaults.OrderId, Action = "REPAIR_COMPLETED", RepairId = record.RepairId,
            Detail = "Both sides repaired.", VersionBefore = record.VersionAfter, VersionAfter = record.VersionAfter
        }, Pk);

        _hub.Log("reconciler", "ok", "repair-complete",
            $"COMPLETE   {record.RepairId}: Northstar and carrier repaired. Reconcile again to prove it.",
            repairId: record.RepairId, versionAfter: record.VersionAfter);
    }

    // ---------------------------------------------------------------- reads

    private async Task<(OrderDocument? Order, string? ETag)> ReadOrderAsync()
    {
        try
        {
            var r = await Orders.ReadItemAsync<OrderDocument>(DemoDefaults.OrderId, Pk);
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
        => await _carrier.GetFromJsonAsync<List<Label>>($"labels?orderId={Uri.EscapeDataString(DemoDefaults.OrderId)}", EventHub.Json)
           ?? new List<Label>();

    private async Task<List<RepairRecord>> ListRepairsAsync() => await QueryAsync<RepairRecord>("repair");

    private async Task<List<T>> QueryAsync<T>(string type)
    {
        var results = new List<T>();
        var query = new QueryDefinition("SELECT * FROM c WHERE c.orderId = @o AND c.type = @t")
            .WithParameter("@o", DemoDefaults.OrderId).WithParameter("@t", type);
        using var iterator = Orders.GetItemQueryIterator<T>(query, requestOptions: new QueryRequestOptions { PartitionKey = Pk });
        while (iterator.HasMoreResults) results.AddRange(await iterator.ReadNextAsync());
        return results;
    }

    /// <summary>Everything the browser's picture needs, as one JSON-friendly object. Null parts mean "not reachable / not seeded".</summary>
    public async Task<object> SnapshotAsync()
    {
        OrderDocument? order = null;
        List<Label> labels = new();
        List<RepairRecord> repairs = new();
        List<AuditRecord> audits = new();
        bool carrierUp = true, cosmosUp = true;

        try
        {
            order = (await ReadOrderAsync()).Order;
            if (order is not null)
            {
                repairs = (await ListRepairsAsync()).OrderBy(r => r.CreatedAt).ToList();
                audits = (await QueryAsync<AuditRecord>("audit")).OrderBy(a => a.At).ToList();
            }
        }
        catch { cosmosUp = false; }

        try { labels = (await GetLabelsAsync()).OrderBy(l => l.LabelId, StringComparer.Ordinal).ToList(); }
        catch { carrierUp = false; }

        return new
        {
            order = order is null ? null : new { order.Requested, order.Reserved, order.Version, order.UpdatedAt },
            expected = new { reserved = order?.Requested, labels = 1 },
            labels = labels.Select(l => new { l.LabelId, l.Status }),
            repairs = repairs.Select(r => new { r.RepairId, r.Status, r.ExpectedVersion, r.VersionAfter, r.ReleasedUnits, r.PreserveLabelId, r.CancelLabelIds }),
            audits = audits.Select(a => new { a.Action, a.Detail, a.RepairId, a.VersionBefore, a.VersionAfter, a.At }),
            carrierUp,
            cosmosUp
        };
    }
}
