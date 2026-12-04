# Demo 4 — Recovery — Solution guide

Part of the demos for the talk ***Idempotency, Exactly-Once, and Other Lies We Tell Ourselves***.

This document explains the Visual Studio solution behind Demo 4: what each project is, what each file does, and how the pieces fit together at runtime. You should be able to read it, open the code, and follow along without running anything.

| If you want to... | Read |
| --- | --- |
| Know what the demo shows and how to run it | [`README.md`](README.md) |
| Understand the code | **this document** |
| Present the demo | [`DEMO-SCRIPT.md`](DEMO-SCRIPT.md) and [`FACILITATOR-GUIDE.md`](FACILITATOR-GUIDE.md) |

---

## 1. The idea in one paragraph

Demos 1 and 2 left a mess behind: order `NS-10482` asked for **one** unit but has **two reserved**, and the carrier holds **two active labels**. Demo 3 showed how to prevent that. Demo 4 asks the other question: *the incident has already happened; can the system explain it and repair it safely?*

The answer in code is a three-step routine that treats recovery as just another business operation:

1. **Reconcile**: read what Northstar says and what the carrier says, compare both with what *should* be true, and report the differences. Read-only.
2. **Plan**: propose a repair from those findings. Also read-only. The plan has its own identity (`RepairId`) and names the order version it was based on.
3. **Apply**: execute the plan with a version guard, an atomic commit, an audit trail, and a design that survives a crash halfway through and a repeat of the whole thing.

Then **reconcile again** to prove the result.

This demo needs **only the Cosmos DB emulator**. There is no Service Bus and no Azure Functions host. The "incident" is **seeded directly** into the stores, rather than produced by running the earlier demos.

## 2. The solution at a glance

The solution file is [`Demo4.Recovery.slnx`](Demo4.Recovery.slnx). It has two folders:

- **`/src/`**: the three projects (below).
- **`/Solution Items/`**: the three Markdown documents and `Start-Demo.ps1`, shown in Solution Explorer for convenience.

| Project | Kind | What it is | Port |
| --- | --- | --- | --- |
| `Demo4.Shared` | Class library | Order, repair record, audit and label types; the live-feed event; the Cosmos DB client factory. | n/a |
| `Demo4.CarrierApi` | ASP.NET Core web API | The mock carrier. This version can **list, seed, cancel**, and reset labels. Canceling is idempotent. | **7204** |
| `Demo4.Web` | ASP.NET Core web app | The **reconciler** (all the recovery logic) *and* the demo page. | **7104** |

All three target **.NET 10** with nullable reference types and implicit usings.

### Project references

```mermaid
flowchart BT
    Shared[Demo4.Shared]
    Carrier[Demo4.CarrierApi] --> Shared
    Web[Demo4.Web] --> Shared
```

The only NuGet packages are `Microsoft.Azure.Cosmos` (3.x, floating) and `Newtonsoft.Json` (the Cosmos DB SDK's JSON dependency, referenced explicitly), both in `Demo4.Shared`.

## 3. How the pieces fit together at runtime

```mermaid
flowchart LR
    Browser["Browser"]
    subgraph Web["Demo4.Web :7104"]
        API["Minimal API"]
        Rec["Reconciler<br/>reconcile · plan · repair"]
        Poller["SnapshotPoller"]
        Hub["EventHub"]
    end
    DB[("Cosmos DB<br/>order · repair records · audit")]
    subgraph Carrier["Demo4.CarrierApi :7204"]
        Endpoints["GET /labels<br/>POST /labels/{id}/cancel<br/>POST /admin/seed, /admin/reset"]
        Store["LabelStore"]
    end

    Browser -- "POST /api/reset, reconcile, plan, repair" --> API
    API --> Rec
    Rec -- "read / transactional batch" --> DB
    Rec -- "list, seed, cancel" --> Endpoints
    Endpoints --> Store
    Poller --> Rec
    Rec -- "SnapshotAsync" --> DB
    Rec -- "SnapshotAsync" --> Endpoints
    Endpoints -- "log lines" --> API
    Rec --> Hub
    Poller --> Hub
    API --> Hub
    Hub -- "Server-Sent Events" --> Browser
```

There is no separate "system under test" process here. The thing being demonstrated is the recovery *logic*, so it lives in the web app's `Reconciler` class, with the two "systems of record" it reconciles being Cosmos DB (Northstar's view) and the carrier API (the carrier's view).

## 4. `Demo4.Shared`: the common vocabulary

### `Models.cs`

| Type | Purpose |
| --- | --- |
| `DemoDefaults` | Order id `NS-10482`, the **incident version `7`** (the version the order is seeded at), and the `Idempotency-Key` / `Idempotent-Replayed` header names. |
| `OrderDocument` | Northstar's view of the order: `Requested`, `Reserved`, `Version`, `UpdatedAt`, and the Cosmos DB `_etag` used for optimistic concurrency. Partition key `/orderId`. |
| `RepairRecord` | The **durable record of a repair**. Its `Id` *is* the `RepairId` (for example, `repair:NS-10482:001`), so committing the same repair twice conflicts. Holds the expected version, the version after, units released, the label to keep, the labels to cancel, a reason, and a **`Status` of `Committed` or `Completed`**. |
| `AuditRecord` | One entry per repair action: `Action` (`REPAIR_COMMITTED`, `LABEL_CANCELLED`, `REPAIR_COMPLETED`, `REPAIR_REJECTED_STALE`), a human-readable `Detail`, the `RepairId`, and the version before/after. This is how the system *explains what it did*. |
| `Label` | The carrier's label: `LabelId`, `OrderId`, **`Status` (`Active` or `Canceled`)**, created and canceled times. |
| `DemoEvent` | One line in the live terminal. `Source` is operator, reconciler, carrier, or system. `Kind` drives the animation (`observe-northstar`, `reconciled`, `planned`, `repair-committed`, `repair-crash`, `repair-resume`, `label-canceled`, `repair-complete`...). |

All the order-related documents share one container and one logical partition per order, so a single transactional batch can write several of them atomically.

### `CosmosClientFactory.cs`

Same as in the other demos: `Create` (gateway mode and a relaxed certificate check for a `localhost` endpoint, i.e. the emulator) and `EnsureProvisionedAsync` (creates the database and container, retrying while the emulator starts).

## 5. `Demo4.CarrierApi`: the carrier's side of the story

Compare with the carriers in Demo 2 and 3. This one does **not create** labels on request. Its job here is to *hold* the labels the incident left behind and to offer a safe way to cancel one.

### `LabelStore.cs`

An in-memory, lock-protected list of labels, numbered from **901**.

- `Seed(orderId, count)` creates `count` **Active** labels at once (the incident setup).
- `Cancel(labelId)` marks a label as **Canceled**. If it was already canceled, it changes nothing and says so. **Canceling is naturally idempotent**, which is what makes it safe to retry.
- `List` returns copies of the labels; `Reset` clears everything.

### `Program.cs`

| Endpoint | What it does |
| --- | --- |
| `GET /labels?orderId=` | Lists labels, Active, and Canceled. |
| `POST /labels/{id}/cancel` | Cancels a label. **Logs the `Idempotency-Key` it was sent**. If the label was already canceled, answers `200` with `Idempotent-Replayed: true` and logs a `NO-OP`. Returns `404` for an unknown label. |
| `POST /admin/seed?orderId=&count=` | Creates the incident: by default, two Active labels (`L-901`, `L-902`). |
| `POST /admin/reset` | Clears all labels; numbering restarts at `L-901`. |
| `GET /health` | Liveness. |

### `CarrierEvents.cs`

Sends the carrier's log lines (`RECEIVED`, `CANCELLED`, `NO-OP`...) to the web app so they appear in the terminal; best-effort, and also echoed to the carrier's own console.

`appsettings.json`: URL `http://localhost:7204`; `Demo:EventSink` `http://localhost:7104/api/events`. Environment overrides use the `DEMO4_` prefix.

## 6. `Demo4.Web`: the reconciler and the page

### `ReconcilerModels.cs`: the records the logic passes around

| Type | Purpose |
| --- | --- |
| `Finding(Code, Title, Detail)` | One thing found wrong. |
| `ReconcileResult` | `Status` (`MISMATCH` or `CONSISTENT`), what Northstar says (version, requested, reserved), what is expected, the active label ids, the findings, and a timestamp. |
| `PlanStep`, `RepairPlan` | A proposed repair: a stable `RepairId`, the `ExpectedVersion` it is based on, the version after, units to release, the label to preserve, the labels to cancel, and a list of human-readable steps. |
| `RepairOutcome(Status, Message)` | What happened when a repair was attempted: `Completed`, `Duplicate`, `Resumed`, `Stale`, `Crashed`, or `Error`. |
| `IdRow` | A tiny helper type for "select only the IDs" queries. |

### `Reconciler.cs`: all the recovery logic (the heart of the demo)

A singleton that holds the last reconcile result (`Last`) and the current plan (`Plan`) in memory, and exposes these operations.

#### `ResetAsync`: seed the incident

1. Tell browsers to reset; make sure the database and container exist.
2. **Delete everything** in the order's partition (order, repair records, audit entries).
3. Upsert the damaged order: `Requested = 1`, **`Reserved = 2`**, **`Version = 7`**.
4. Ask the carrier to reset, then to seed **two Active labels**.

Now the world looks like the aftermath of Demos 1 and 2.

#### `ReconcileAsync`: compare durable evidence (read-only)

1. Read the order from Cosmos DB and the labels from the carrier. Log what each says (`NORTHSTAR`, `CARRIER`) and what is expected (`EXPECTED`).
2. Apply the rules to produce **findings**:
   - `RESERVATION_MISMATCH`: `Reserved` is not equal to `Requested`.
   - `DUPLICATE_LABEL`: more than one **Active** label.
   - `MISSING_LABEL`: no Active label. (This one needs a person; the demo reports it but does not repair it.)
3. No findings → **CONSISTENT**; otherwise **MISMATCH**. Remember the result in `Last` and publish it to the page.

Expected state is simply: reserved equals requested, and exactly one active label. The routine never guesses from one log line; it compares what is *stored* on each side.

#### `PlanAsync`: propose, change nothing

Requires a **MISMATCH** from the last reconcile. Then:

1. Pick the next `RepairId`: `repair:NS-10482:` plus a three-digit number one higher than the number of repair records that already exist.
2. Work out the repair: **release** `Reserved − Requested` units; **preserve** the earliest active label (the one the customer can already see); **cancel** the other active labels.
3. Build the steps: preserve, cancel each duplicate, release the units, record the repair.
4. Create the `RepairPlan` with `ExpectedVersion` = the order version that was reconciled (7) and `VersionAfter` = that plus one.

Why a plan carries an `ExpectedVersion`: **repair commands can be stale too.** A plan based on version 7 must not be applied to an order that has since moved to version 8.

#### `RepairAsync`: guarded, atomic, retry-safe

A repair is two writes in two systems (Cosmos DB, then the carrier), so it cannot be one transaction. The design makes the gap survivable:

**A. Is this a retry?**
Look for a repair record with this `RepairId`. If found, hand off to `DuplicateOrResumeAsync` (below). The repair record is the memory that makes a repeat recognizable.

**B. Is the plan stale?**
Read the order. If `Version != plan.ExpectedVersion`, call `RejectStaleAsync`: log `REJECTED`, write a `REPAIR_REJECTED_STALE` audit entry, change nothing else, return `Stale`.

**C. Commit the Northstar side in one transactional batch** (all or nothing, in the order's partition):

| In the batch | Notes |
| --- | --- |
| Replace the **order**: `Reserved -= ReleaseUnits`, `Version + 1` | Guarded by `IfMatchEtag`, so it fails if the order changed since it was read. |
| Create the **repair record** with `Status = Committed` | Its ID is the `RepairId`, so a second creation conflicts. |
| Create an audit entry `REPAIR_COMMITTED` | Why the change was made. |

If the batch fails because the **order's ETag moved**, it is treated as stale. If it fails because the **repair record already exists**, somebody else got there first, so it is treated as a duplicate or resume. Anything else is reported as an error.

**D. Finish the carrier side (`CompleteCarrierSideAsync`)**
For each label to cancel:

1. Call `POST /labels/{id}/cancel` with `Idempotency-Key = {RepairId}:{labelId}`. Canceling twice is a no-op.
2. Write a `LABEL_CANCELLED` audit entry.

Then re-read the repair record, set its `Status` to **`Completed`** (again ETag-guarded), and write a `REPAIR_COMPLETED` audit entry.

**`DuplicateOrResumeAsync`** is what makes the whole thing safe to repeat:

- Record is **`Completed`** → **DUPLICATE**: nothing to do, nothing changes.
- Record is **`Committed`** (only the Northstar half happened) → **RESUME**: skip the Northstar side and run only `CompleteCarrierSideAsync`.

The record's `Status` (`Committed` versus `Completed`) is the durable answer to "how far did this repair get?"

#### Failure injection: crash after commit

`RepairAsync(plan, "crash-after-commit")` stops right after step C: it logs `CRASH`, returns `Crashed`, and never calls the carrier. The world is now **half-repaired**: Northstar is at v8 with `Reserved 1`, but label `L-902` is still Active. Pressing **Replay repair** re-runs the same plan, finds the record in `Committed` state, and **resumes**, canceling only the missing label.

#### `StaleAttemptAsync`: an old plan arrives

Builds a plan that expects the original incident version (7) and a fresh `RepairId`, and submits it. If the order has already been repaired (now v8), the version guard rejects it. If the order is still at v7, it is not stale, so the demo declines to run it and tells the presenter to apply the repair first.

#### Reads and `SnapshotAsync`

Private helpers read the order, repair records, and labels. `SnapshotAsync` collects everything the page needs in one object: the order (requested, reserved, version), the expected values, the labels with status, the repair records, the audit entries, and whether Cosmos DB and the carrier are reachable.

### `SnapshotPoller.cs`

A background service that calls `Reconciler.SnapshotAsync()` every **700 ms** and publishes the result to the browser if it changed. Errors (emulator not up yet) are ignored until the next tick. This is the "ground truth" channel: the two side panels, the repair record list and the audit list all come from real stored data, so the page can be watched changing as the repair runs.

### `EventHub.cs`

The same in-memory publish/subscribe object as in the other demos: a backlog of the last log lines plus the **latest** of each named state frame (`snapshot`, `reconcile`, `plan`), replayed to any browser that connects; `Reset` clears the backlog.

### `Program.cs`: the endpoints

| Endpoint | What it does |
| --- | --- |
| `GET /` | The single page from `wwwroot`. |
| `GET /api/config` | Order ID and the incident version. |
| `POST /api/reset` | `Reconciler.ResetAsync`: seed the incident. |
| `POST /api/reconcile` | `ReconcileAsync`: compare and report. |
| `POST /api/plan` | `PlanAsync`: propose a repair. |
| `POST /api/repair?fault=` | `RepairAsync` on the **current plan**. `fault=crash-after-commit` triggers the simulated crash. **Posting it again retries the repair**, which is how *Replay repair* works. Returns 409 if there is no plan yet. |
| `POST /api/repair/stale` | `StaleAttemptAsync`: a second repairer with an old plan. |
| `POST /api/events` | Where the carrier posts its log lines. |
| `GET /api/status` | TCP-probes Cosmos DB and the carrier (the status pills). |
| `GET /api/stream` | The Server-Sent Events stream. |

Configuration comes from `appsettings.json` (URL `http://localhost:7104`, the Cosmos DB emulator connection, database `demo4`, container `order-workflow`, carrier URL), an optional `appsettings.local.json`, and `DEMO4_` environment variables.

### The live stream

| Event | Carries | Browser reaction |
| --- | --- | --- |
| `log` | A `DemoEvent` | Adds a terminal line. |
| `snapshot` | Order, labels, repair records, audit | Updates both panels, the lists, and ticks off plan steps as they become true. |
| `reconcile` | A `ReconcileResult` | Shows the verdict badge (MISMATCH or CONSISTENT) and the findings. |
| `plan` | A `RepairPlan` | Shows the **Proposed repair** card with the guard (`expectedVersion`). |
| `reset` | Nothing | Clears the visuals. |

### `wwwroot`: the page

| File | Role |
| --- | --- |
| `index.html` | Header with status pills; five numbered buttons (**Seed the incident**, **Reconcile**, **Plan repair**, **Apply repair**, **Reconcile again**) and three retry-safety buttons (**Replay repair**, **Apply, then crash**, **Old plan arrives**); a three-part "before and after" view (**Northstar · Cosmos DB** on the left, the **verdict** in the middle, the **Carrier** on the right); the **Proposed repair** card; **Repair record** and **Audit** lists; a debrief box; the terminal. |
| `app.js` | No dependencies. Renders the snapshot, reconciles the result, and "releases" when the repair record exists; marks panels as good or bad (reserved equals requested; exactly one active label). Wires buttons and shortcuts (`R`, `C`, `P`, `A`, `V`, `Y`, `K`, `S`, `L`). |
| `app.css` | Styling, themes, reduced-motion support. |

Two small details:

- **Replay repair** and **Apply repair** call the *same* endpoint. The difference is purely what the stored repair record says.
- **The verdict dims** once the world changes. A reconcile result is a photograph of the evidence at one moment; `app.js` compares the verdict's signature with the current snapshot and marks it out of date, asking you to reconcile again.

## 7. Following one run through the code

1. **Seed the incident** → `Reconciler.ResetAsync`. Order v7, Reserved 2; carrier has `L-901`, `L-902`, both Active. Both panels turn red.
2. **Reconcile** → `ReconcileAsync`. Findings: `RESERVATION_MISMATCH` (+1 unit) and `DUPLICATE_LABEL` (two active, expected 1). **MISMATCH.** Nothing changed.
3. **Plan repair** → `PlanAsync`. Plan `repair:NS-10482:001`, guarded by `expectedVersion = 7`: preserve `L-901`, cancel `L-902`, release 1 unit, record the repair. Nothing changed.
4. **Apply repair** → `RepairAsync`.
   - No existing record; order is at v7, matching the plan.
   - One batch: order → **v8, Reserved 1**; repair record `Committed`; audit `REPAIR_COMMITTED`.
   - Carrier: `POST /labels/L-902/cancel` with `Idempotency-Key = repair:NS-10482:001:L-902`. `L-902` → Cancelled. Audit `LABEL_CANCELLED`.
   - Repair record → `Completed`; audit `REPAIR_COMPLETED`.
5. **Reconcile again** → one active label, `Reserved == Requested`. **CONSISTENT.** That is the proof.

**The retry-safety buttons**

- **Replay repair** (after step 4): the record exists and is `Completed` → **DUPLICATE**; nothing changes.
- **Old plan arrives** (after step 4): a plan that expects v7 meets an order at v8 → **REJECTED (stale)**, with an audit entry; nothing else changes.
- **Apply, then crash** (instead of step 4): the batch commits (v8, Reserved 1, record `Committed`), then the repairer "dies" before calling the carrier. Reconcile now reports a half-repaired world (the reservation is right, the duplicate label is still Active). **Replay repair** finds the `Committed` record → **RESUME**: it cancels the label and marks the record `Completed`. Reconcile reports CONSISTENT.

## 8. External resources

| Resource | Name | Defined in |
| --- | --- | --- |
| Cosmos DB | database `demo4`, container `order-workflow`, partition key `/orderId` | Created on demand by `EnsureProvisionedAsync`. Emulator connection in `Demo4.Web/appsettings.json`. |
| Carrier | in-memory, `L-901` and up | `Demo4.CarrierApi` |
| Ports | web `7104`, carrier `7204` | `Urls` in each `appsettings.json` |

No Service Bus, Azure Storage (Azurite), or Functions host is used, so there is no Service Bus fragment in this demo's folder. Emulator setup is in [`..\EMULATORS.md`](../EMULATORS.md).

## 9. `Start-Demo.ps1`

Checks that the Cosmos DB emulator is listening, builds the solution, starts the carrier and the web app each in its own PowerShell window (`dotnet run --no-build`), waits for both ports, and opens the browser at `http://localhost:7104`. It skips any component whose port is already in use. Switches include `-StartEmulators`, `-NoBrowser` and `-NoBuild`.

## 10. Where to start reading

1. `Demo4.Web/Reconciler.cs`: `ReconcileAsync`, `PlanAsync`, then `RepairAsync` and `DuplicateOrResumeAsync`. The entire lesson is in this file.
2. `Demo4.Shared/Models.cs`: especially `RepairRecord` and its `Committed` / `Completed` status.
3. `Demo4.CarrierApi/LabelStore.cs`: why canceling is safe to repeat.
4. `Demo4.Web/SnapshotPoller.cs`: how the page shows what is really stored.
5. The rest (hub, page, scripts) makes the recovery visible without changing it.

The takeaway in code form: this is not a rollback. The system performs a **compensating business operation** (release the reservation, cancel the extra label, record why) and uses the same tools as before (identity, version guards, atomic commits, audit) to make that operation safe.
