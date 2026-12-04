# Demo 4 — Recovery

Part of the demos for the talk ***Idempotency, Exactly-Once, and Other Lies We Tell Ourselves***.

**The question this demo answers:** *The incident already happened. Can the system explain what happened, and repair it safely?*

**Short answer:** yes, if recovery is treated like any other business operation. **Reconcile** by comparing durable evidence, **plan** a repair that changes nothing, then **apply** it with its own identity, a version guard, and an audit trail. Then reconcile again to prove it.

This demo needs only the **Cosmos DB emulator**. There is no Service Bus and no Azure Functions host.

---

## The story

Order `NS-10482` at Northstar Parts asked for **one** unit. After the failures in [Demo 1](../Demo1-MessageCameBack/README.md) and [Demo 2](../Demo2-CarrierAlreadyDidIt/README.md), the damage is done:

- Northstar has **two units reserved** (order version 7).
- The carrier holds **two active labels**, `L-901` and `L-902`.
- The intended state is one of each.

Prevention is only half of reliability. A durable system also has to answer: *what actually happened, what should have happened, and what action is safe now?*

## What you will see

The page shows three views of the same order: **Northstar's record** (left), **the carrier's record** (right), and a **verdict** (center). You will step through four moves:

1. **Reconcile** compares the three views and says **MISMATCH**, with the specific findings.
2. **Plan** proposes a repair: preserve the valid label, cancel the duplicate, release the excess reservation, record why. Nothing changes yet.
3. **Apply** executes it. The order moves v7 → v8, reserved 2 → 1, label `L-902` is canceled, and the repair and its audit trail are recorded.
4. **Reconcile again** says **CONSISTENT**. That is the proof.

## Run it yourself

### Prerequisites

Docker Desktop (for the Cosmos DB emulator), the .NET 10 SDK, and PowerShell. Details: [`../EMULATORS.md`](../EMULATORS.md).

### Start

From the `Demos` folder:

```powershell
.\Start-Emulators.ps1                      # once
.\Demo4-Recovery\Start-Demo.ps1            # build, then start the carrier and web client
```

Your browser opens at **http://localhost:7104**. Wait for the three status pills to be green.

### Walk through it

1. Press **1 Seed the incident** (`R`). This plants the damage: order v7 with Reserved 2, and carrier labels L-901 and L-902.
2. Press **2 Reconcile** (`C`). Read the terminal: what Northstar says, what the carrier says, what is expected, and the verdict.
3. Press **3 Plan repair** (`P`). Read the four steps and the guard (`expectedVersion 7`). Nothing has changed.
4. Press **4 Apply repair** (`A`). Watch the plan's boxes tick, the order move to v8, `L-902` get struck through, and the repair record and audit list fill in.
5. Press **5 Reconcile again** (`V`). The verdict turns green.

Then try the **retry-safety** buttons:

| Button (key) | What it shows |
| --- | --- |
| **Replay repair** (`Y`) | Applying the same repair again is a **DUPLICATE**: nothing changes. |
| **Old plan arrives** (`S`) | A repair planned against v7 when the order is now v8 is **rejected as stale**. |
| **Apply, then crash** (`K`) | Seed, reconcile and plan first. The repair commits the Northstar side, then "crashes" before canceling the label. Reconcile shows a half-repaired world; **Replay repair** resumes and finishes only the missing half. |

Keyboard: `R`, `C`, `P`, `A`, `V`, `Y`, `K`, `S`, and `L` to clear the terminal.

## How it works

```mermaid
flowchart TD
    R[Reconcile<br/>read-only] -->|MISMATCH| P[Plan<br/>read-only]
    P --> A[Apply repair]
    A --> N["1. One Cosmos DB transaction:<br/>release reservation + version bump<br/>+ repair record + audit"]
    N --> C["2. Carrier: cancel duplicate label<br/>(idempotent)"]
    C --> D["3. Mark the repair record Completed"]
    D --> V[Reconcile again<br/>CONSISTENT]
```

All the logic is in [`src/Demo4.Web/Reconciler.cs`](src/Demo4.Web/Reconciler.cs).

### Reconcile (read-only)

Reads the order from Cosmos DB and the labels from the carrier, then compares them with the intended state: **reserved equals requested**, and **exactly one active label**. Findings are `RESERVATION_MISMATCH`, `DUPLICATE_LABEL` and `MISSING_LABEL` (the last needs a person; this demo reports it but does not repair it). It never guesses from a single log line: it compares durable evidence.

### Plan (read-only)

From the last reconcile, it proposes: keep the earliest active label, cancel the other active labels, release the excess reservation, and record the repair. The plan carries a stable **`RepairId`** (for example, `repair:NS-10482:001`) and an **`ExpectedVersion`** (the order version that was reconciled). Because **repair commands can be retried and can be stale, too.**

### Apply (guarded, atomic, retry-safe)

1. If a repair record with that `RepairId` already exists: **Completed** means **DUPLICATE** (do nothing); **Committed** means **RESUME** (finish the carrier side only).
2. If the order's version is not the `ExpectedVersion`: **REJECTED (stale)**, with an audit entry.
3. Otherwise, one Cosmos DB **transactional batch** in the order's partition: replace the order (reservation released, version + 1, guarded by its **ETag**), create the **repair record** (its id is the `RepairId`, so a second commit conflicts), and create the **audit** entry. All or nothing.
4. Then call the carrier to cancel each duplicate label with `Idempotency-Key = {RepairId}:{labelId}` (canceling twice is a no-op), add audit entries, and mark the repair record **Completed**.

A repair is two writes in two systems, so it cannot be one transaction. The repair record's status (**Committed** vs **Completed**) says how far it got, which is what makes a crash in between survivable.

### Why the verdict dims after the repair

A verdict is a photograph of the evidence at one moment. Once the order or the labels change, the old verdict is out of date, so the page says so and asks you to reconcile again.

| Resource | Name |
| --- | --- |
| Cosmos DB | database `demo4`, container `order-workflow`, partition key `/orderId` |
| Order | `NS-10482`, Requested 1, Reserved 2, **version 7** when seeded |
| Carrier labels | `L-901`, `L-902` (both Active when seeded) |
| Repair ID | `repair:NS-10482:001` (the next free number when planned) |
| Ports | web client `7104`, carrier `7204` |

## What to look at in the code

For a guided tour of every project and file, see [`SOLUTION-GUIDE.md`](SOLUTION-GUIDE.md).

| File | What to look for |
| --- | --- |
| `src/Demo4.Web/Reconciler.cs` | `ReconcileAsync`, `PlanAsync`, and `RepairAsync` (the transactional batch, the stale check, duplicate and resume handling). |
| `src/Demo4.Shared/Models.cs` | The order, **repair record**, and audit documents. |
| `src/Demo4.CarrierApi/Program.cs` | The idempotent `POST /labels/{id}/cancel`. |
| `src/Demo4.Web/SnapshotPoller.cs` | How the page reads the real state, so you can watch it change. |

## Try it yourself

- **Skip the guard.** Remove the `ExpectedVersion` check and the ETag in `RepairAsync`, then use **Old plan arrives**. What happens to the order?
- **Skip the repair record.** What does **Replay repair** do now?
- **Add a rule.** Teach the plan to keep the *latest* label instead of the earliest. Where would a person want to review that choice?
- **Make the carrier flaky.** Add a failure to `POST /labels/{id}/cancel` and see how **Apply, then crash**, plus **Replay repair** recovers.

## The takeaway

What Riley just did isn't necessarily rollback. In distributed workflows, we often can't rewind the universe, so we perform a **compensating business operation**: release the reservation, cancel the extra label, and record why. The incident ended **because nothing failed, but because the system could explain what happened and safely recover.**

## Troubleshooting

| Symptom | Fix |
| --- | --- |
| A status pill is red | Start the missing piece. Emulator: `..\Start-Emulators.ps1`. |
| Page shows dashes | Press **Seed the incident** (`R`). |
| Reconcile says CONSISTENT at the start | State from an earlier run. Press **Seed the incident**. |
| Cosmos connection or certificate errors | Scheme mismatch (Windows emulator `https://`, Linux container `http://`). Fix it in `src/Demo4.Web/appsettings.json`; see `..\EMULATORS.md`, section 5. |
| Carrier lines missing from the terminal | Is the web client up on 7104? See `Demo:EventSink` in the carrier's `appsettings.json`. |
| Port 7104 or 7204 in use | Close the old windows. |

Presenter material (stage script, rehearsal notes, rescue plans) is in [`FACILITATOR-GUIDE.md`](FACILITATOR-GUIDE.md) and [`DEMO-SCRIPT.md`](DEMO-SCRIPT.md).
