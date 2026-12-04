# Lab 4: Reconcile and repair

**About 9 minutes. One file, four short edits.** Labs 2 and 3 stop new damage. But Riley's order was damaged *before* those fixes existed: reserved twice, with two live labels. You cannot un-send a message or un-create a parcel, so you repair the state instead. And because repairs get retried too, the repair itself must be safe to run twice.

**Pass:** `.\Check-Lab.ps1 -Lab 4` seeds the damaged order, reconciles, plans, applies the repair **twice**, and sees one repair record and a consistent order: `Reserved 1`, L-901 active, L-902 canceled.

## The idea

Fixing the code prevents *future* duplicates. It does nothing for orders that are already wrong. Recovery is a three-step process, and each step is deliberately separate:

| Step | What it does | Changes anything? |
| --- | --- | --- |
| **Reconcile** | Compare three sources of truth: what Northstar's database says, what the carrier says, and what *should* be true (one unit reserved, one label for a one-unit order). It reports `CONSISTENT` or `MISMATCH`, with findings | No |
| **Plan** | Work out a repair from the findings: how many units to release, which label to keep, which to cancel. The plan gets a **stable `RepairId`** and remembers the **order version it was planned against** | No |
| **Repair** | Apply the plan once, and record that it was applied | Yes, exactly once |

The repair uses the same discipline as Lab 2, because a repair command can be retried, replayed or run by two operators at once:

- If this `RepairId` is already recorded, it is a **retry**: do nothing (or finish what was left undone).
- If the order has moved on since the plan was made, the plan is **stale**: refuse, and reconcile again.
- Otherwise commit the order change, the repair record and an audit entry in **one batch**, then cancel the duplicate label at the carrier.

This is not a rollback. You cannot rewind the world, so you do a *compensating* business operation: "reserve stock" is compensated by "release stock", "create label" by "cancel label". The compensation must itself be idempotent.

### Words you will see

| Word | Meaning |
| --- | --- |
| **Reconcile** | Compare the order, the carrier's labels and the expected state, and list the differences |
| **Finding** | One difference, such as `RESERVATION_MISMATCH` or `DUPLICATE_LABEL` |
| **RepairId** | The stable identity of one repair, like an operation ID: `repair:NS-10482:001` |
| **Repair record** | A document saying "this repair was applied". Status `Committed` means the order side is done; `Completed` means the carrier side is done too |
| **Compensation** | A new business operation that undoes the effect of an earlier one (release stock, cancel a label) |

## 1. Start and see the problem (about 4 minutes)

```powershell
.\Start-Lab.ps1 -Lab 4
```

If the buttons look like the previous lab's, press **F5** in the browser. Wait for four green pills. You need the **Recovery** buttons: **I**, **C**, **P**, **A**.

**Do:** press **I Seed incident**.

**What happens:** The app builds the damage that the naive service in Lab 1 would have done *before* any fix: it sets order NS-10482 to **version 7** with `Requested 1` but **`Reserved 2`**, and makes the carrier hold **two active labels, L-901 and L-902**. You are Riley, the morning after. (This is a fake incident, so you don't have to repeat Lab 1's failures to get it.)

**You should see:** `Reserved 2` (red) with the red banner, version `v7`, and two labels at the carrier with a red banner *"One order, 2 active labels: the carrier will ship it 2 times."*

**Do:** press **C Reconcile**.

**What happens:** Nothing is changed. The reconciler reads the order from Cosmos DB, asks the carrier for its labels, works out what is expected (one unit, one label, because the customer asked for one unit), and compares.

**You should see:** A **Recovery** panel with the verdict **`MISMATCH`**: *order v7: reserved 2 (expected 1), 2 active label(s) (expected 1)*, and two findings: `RESERVATION_MISMATCH: Reserved 2, requested 1: +1 unit(s)` and `DUPLICATE_LABEL: 2 active labels (L-901, L-902), expected 1`. The log shows `NORTHSTAR`, `CARRIER`, `EXPECTED`, and `RESULT` lines: three views of the same order. You are not guessing from one log line; you are comparing durable evidence.

**Do:** press **P Plan repair**.

**What happens:** The reconciler proposes a repair from those findings. It also fixes the repair's identity (`repair:NS-10482:001`) and remembers it was planned against order **version 7**.

**You should see:** A plan headed `repair:NS-10482:001 (expects v7, moves the order to v8)`, but with **only one step: "Record the repair"**. There is nothing to preserve, nothing to cancel, and nothing to release.

**The problem, and why:** The reconciler found the damage, but the planner does not act on it: the starter plan always says "release 0, keep nothing, cancel nothing". If you pressed **A Apply repair** now, the order would move to v8 with `Reserved` still 2, the duplicate label still active, and no record of what was done. (Don't press it.) Fixing the planner is edit 4.1; making the repair safe is 4.2 to 4.4.

## 2. Edit

Open `Labs\Lab4-Reconcile\start\Lab.Web\Reconciler.cs` and search for `TODO Lab 4`. All four edits are in this one file. The helpers you need already exist: `TryReadRepairAsync`, `DuplicateOrResumeAsync`, `RejectStaleAsync`, `RepairBatchFailedAsync`, and `CompleteCarrierSideAsync`. **Do 4.1 first**: without a plan, the repair has nothing to apply.

### 4.1 Plan the repair (`PlanAsync`)

**Where:** `PlanAsync`, `TODO Lab 4.1`. The starter sets `release = 0`, `preserve = null`, and an empty `cancel` list.

**What to do:** Compute them from `Last`, the result of the last reconcile:

- **Units to release:** The excess, `Reserved` minus `Requested`, but never below zero.
- **Label to keep:** The first active label. It is the earliest, the one the customer may already have been told about.
- **Labels to cancel:** All the other active labels.

```csharp
var release = Math.Max(0, Last.Reserved - Last.Requested);
var preserve = Last.ActiveLabelIds.FirstOrDefault();
var cancel = Last.ActiveLabelIds.Skip(1).ToList();
```

The next three edits are in `RepairAsync`, which applies a plan.

### 4.2 A recorded repair is a retry

**Where:** `RepairAsync`, `TODO Lab 4.2`, before anything else.

**What to do:** Look up the repair record by `plan.RepairId`. If one exists, this repair has already been (at least partly) applied, so do not apply it again: hand the record to `DuplicateOrResumeAsync`. It answers `DUPLICATE` if the record is `Completed`, and if it is only `Committed` (the order side finished but the carrier side did not, for example after a crash), it finishes the carrier side and answers `Resumed`.

```csharp
var existing = await TryReadRepairAsync(plan.RepairId);
if (existing is not null) return await DuplicateOrResumeAsync(existing);
```

**What this changes:** Pressing Apply twice, or two operators pressing it at once, can no longer repair twice. (It only works once 4.4 actually writes the record.)

### 4.3 Refuse a stale plan

**Where:** `RepairAsync`, `TODO Lab 4.3`, right after the order is read.

**What to do:** The plan was made against `plan.ExpectedVersion`. If the order is no longer at that version, something changed it since then: the plan describes a world that no longer exists. Return `RejectStaleAsync(...)`, which changes nothing and tells the operator to reconcile again.

```csharp
if (order.Version != plan.ExpectedVersion)
    return await RejectStaleAsync(plan, order.Version);
```

### 4.4 Commit once, then finish the carrier side

**Where:** `RepairAsync`, `TODO Lab 4.4`. The starter is the naive repair: subtract and save, with no identity, no guard, and no record, then cancel the labels. The `record` and `audit` objects are already built just above the TODO for you.

**What to do:** replace the naive repair with two phases.

1. **The Northstar side, in one batch:** `ReplaceItem` the order with `IfMatchEtag = read.ETag` (so it fails if the order changed), `CreateItem(record)`, and `CreateItem(audit)`. The record's ID *is* the `RepairId`, so a second attempt to create it fails with a conflict. If the batch fails, return `RepairBatchFailedAsync(response, plan, before)`, which works out whether the plan was stale or another attempt got there first.
2. **The carrier side:** call `CompleteCarrierSideAsync(record)`. It cancels the duplicate labels with an idempotency key `{repairId}:{labelId}` (so canceling twice changes nothing) and then marks the record `Completed`.

Between the two phases, a crash leaves a `Committed` record: the Northstar side is done, and the carrier side is not. The next attempt finds that record in step 4.2 and resumes instead of repeating.

```csharp
var batch = Orders.CreateTransactionalBatch(Pk)
    .ReplaceItem(order.Id, order, new TransactionalBatchItemRequestOptions { IfMatchEtag = read.ETag })
    .CreateItem(record)
    .CreateItem(audit);

using var response = await batch.ExecuteAsync();
if (!response.IsSuccessStatusCode) return await RepairBatchFailedAsync(response, plan, before);

hub.Log("reconciler", "warn", "repair-committed",
    $"COMMITTED  {plan.RepairId}: order v{before} to v{before + 1}. One transaction: order + repair record + audit.");

await CompleteCarrierSideAsync(record);
return new RepairOutcome("Completed", "Repair completed.");
```

## 3. Run and check

Save the file, then:

```powershell
.\Start-Lab.ps1 -Lab 4
.\Check-Lab.ps1 -Lab 4
```

A build error is printed in red with the file and line. The check seeds the damage, reconciles, plans, applies the repair **twice**, reconciles again, and says what it saw at each point.

Then do it by hand, one button at a time, and compare with what you should see:

| Press | You should see |
| --- | --- |
| **I**, **C**, **P** | `MISMATCH`, then a plan with four steps: *Preserve L-901*, *Cancel duplicate L-902*, *Release 1 excess unit(s)*, *Record the repair* |
| **A Apply repair** | The log shows `COMMITTED repair:NS-10482:001: order v7 to v8, reserved 2 to 1. One transaction: order + repair record + audit`, then `CALL POST /labels/L-902/cancel Idempotency-Key=repair:NS-10482:001:L-902`, the carrier's `CANCELLED label L-902`, and `COMPLETE`. The order now shows `Reserved 1`, `v8`. L-902 is `Cancelled`. The **Repair records** table has one row: `Completed`, `v7`, `v8`, released `1`, cancelled `L-902` |
| **A** again | `DUPLICATE repair:NS-10482:001 is already recorded as Completed. Nothing changed (order stays v8)`. Nothing moved: `Reserved` is still 1, still one repair record. **This is the point of the lab.** |
| **C Reconcile** | `CONSISTENT`: *Northstar, the carrier and the expected state agree.* Riley's incident is over: not because nothing failed, but because the system could explain what happened and safely recover |

**If something is off:**

| Symptom | Likely cause |
| --- | --- |
| The plan has only "Record the repair" | 4.1 is not done |
| Pressing **A** a second time drops `Reserved` to **0** (and the version goes to v9) with no repair record | 4.2 and 4.4 are missing: the repair is not recorded, so a retry runs it again. This is the same mistake as Lab 1, made during recovery |
| `Reserved` goes to 1 but L-902 is still `Active` | The carrier side did not run: 4.4 must end by calling `CompleteCarrierSideAsync(record)` |
| You pressed **A** before **P** | The reply says there is no plan yet: press **C** then **P** first |

## Stuck?

- `.\Get-Hint.ps1 -Lab 4`, then again for the next hint. The third hint is the full solution as a diff.
- Out of time: `.\Start-Lab.ps1 -Lab 4 -Solution` runs the finished code; press **I**, **C**, **P**, **A**, **A**, **C** to see the ending.

**Stretch (optional):** The check does not exercise 4.3, because nothing moves the order between the plan and the repair. Make something move it: press **I**, **C**, **P**, then open the Cosmos DB Data Explorer at <http://localhost:1234>, find the order `NS-10482` in database `lab`, container `order-workflow`, change `version` from 7 to 8, and save. Now press **A**. What *should* happen, and what does? (With 4.3 done, the repair is refused as stale and nothing changes; without it, the repair applies against an order it was never planned for.)

## Wrap-up

Riley's order: one reservation, one parcel, and a record of every decision and every repair. Three things to remember:

1. Delivery is at-least-once. Make the **decision** idempotent: give the operation an identity and commit it atomically (Lab 2).
2. An effect outside your transaction needs an **outbox** and a key the other side recognises (Lab 3).
3. When damage already happened, **reconcile** and repair with the same discipline: a stable id, an expected version, a record (Lab 4).

Duplicates are inevitable. Corruption isn't.
