# Demo 3 — The Hardened System

Part of the demos for the talk ***Idempotency, Exactly-Once, and Other Lies We Tell Ourselves***.

**The question this demo answers:** *Give the improved architecture the same failures. What happens to the business state?*

**Short answer:** duplicates and stale commands still arrive, but they are recognized and absorbed. The business state stays at **one reservation and one label**. Duplicates still happened. Corruption didn't.

---

## The story

[Demo 1](../Demo1-MessageCameBack/README.md) and [Demo 2](../Demo2-CarrierAlreadyDidIt/README.md) showed two ways a naive system turns uncertainty into duplicate business effects. Here, Northstar Parts has hardened the same order (`NS-10482`). This demo then does four unfair things to it:

| Experiment | What it does | What should happen |
| --- | --- | --- |
| **A. Redeliver it** | Demo 1's failure: commit, then abandon the message. | The redelivery is recognized as a **DUPLICATE**. |
| **B. Send it twice** | The same logical operation as a brand-new transport message. | **DUPLICATE** again: business identity beats message identity. |
| **C. Send old state** | A command that believes the order is at an older version. | **REJECTED_STALE**. |
| **D. Replay carrier call** | The carrier call, repeated with the same idempotency key. | The carrier returns the **original label**. |

This is **not** "exactly once". It is at-least-once delivery with idempotent effects, inside boundaries we control.

## What you will see

A flow diagram with the transaction boundary drawn on it, a scoreboard of the real business state, lists of the stored inbox and outbox records, and a live terminal. After all four experiments, the scoreboard reads:

**Reserved 1 · Labels 1 · Order version 4 · Duplicates absorbed 2 · Stale rejected 1 · Corruption 0**

## Run it yourself

### Prerequisites

Docker Desktop (for the Service Bus and Cosmos DB emulators), the .NET 10 SDK, Azure Functions Core Tools v4 and PowerShell. Details: [`../EMULATORS.md`](../EMULATORS.md).

### Start

From the `Demos` folder:

```powershell
.\Start-Emulators.ps1                       # once
.\Demo3-HardenedSystem\Start-Demo.ps1       # build, then start the carrier, Function host and web client
```

Your browser opens at **http://localhost:7303**. Wait for all five status pills to be green. This demo uses its own queue (`demo3-ship-commands`); if the Service Bus emulator was started before that queue was added to its configuration, restart it with `.\Start-Emulators.ps1 -RestartServiceBus`.

### Walk through it

1. Press **Reset order** (`R`). The order is at **version 3**, Reserved 0, Labels 0.
2. Press **A** (Redeliver it). Watch the order commit and move to **version 4**, then the redelivery arrives and is recognized as a **DUPLICATE**. Reserved stays 1.
3. Press **B** (Send it twice). A different message ID, the same operation ID: **DUPLICATE**.
4. Press **C** (Send old state). **REJECTED_STALE**: the command expected version 2; the order is at 4.
5. Press **D** (Replay carrier call). The carrier returns the original label.
6. Read the scoreboard.

Keyboard: `R`, `A`, `B`, `C`, `D`, and `L` to clear the terminal.

## How it works

The idea in one sentence: **the Function makes one atomic decision in a single Cosmos DB partition, and everything outside that transaction is made safe by identity.**

```mermaid
flowchart LR
    Op[Operator] --> SB[Service Bus]
    SB --> Fn[Function: ShipOrder]
    subgraph P["Cosmos DB: one partition, one atomic commit"]
        O[Order<br/>version + ETag]
        I[Inbox<br/>operation id]
        A[Audit]
        X[Outbox]
    end
    Fn --> P
    X -.relay.-> R[Outbox relay]
    R -->|Idempotency-Key| C[Carrier API]
```

### 1. The decision (`OrderDecider.cs`)

For each command, the Function does the following ([`src/Demo3.Functions/OrderDecider.cs`](src/Demo3.Functions/OrderDecider.cs)):

1. **Inbox check.** Is there already an inbox record for this `OperationId`? Then it is a **DUPLICATE**: write an audit entry and change nothing else.
2. **Version check.** Does the command's `ExpectedVersion` equal the order's current `Version`? If not, **REJECTED_STALE**: record the rejection and an audit entry, and refuse the transition.
3. **Atomic commit (ACCEPTED).** One Cosmos DB **transactional batch** in the order's partition: replace the order (version + 1, reservation applied, guarded by its **ETag**), create the **inbox** record, create the **outbox** record, create the **audit** entry. All of it, or none of it.
4. If the batch fails with a conflict or a failed ETag check, somebody else decided first. Re-read and decide again.

Steps 1 and 2 are a fast path. **The batch is the real guard.** The inbox record's ID is derived from the operation ID, so only one batch can ever create it, and the order's ETag stops two writers from overwriting each other.

### 2. The outbox and the relay (`OutboxRelay.cs`)

The carrier is outside the Cosmos DB transaction, so the Function does **not** call it directly. It writes an **outbox** record in the same atomic commit. [`src/Demo3.Functions/OutboxRelay.cs`](src/Demo3.Functions/OutboxRelay.cs) is a background service that polls for pending outbox records every 500 ms, calls the carrier with `Idempotency-Key = OperationId`, then marks the record as Published. If the relay crashes after calling the carrier, it simply tries again.

### 3. The carrier honors the same identity

[`src/Demo3.CarrierApi/Program.cs`](src/Demo3.CarrierApi/Program.cs): `POST /labels` creates a label, or, if it has seen the `Idempotency-Key` before, returns the **original** label (HTTP 200 with `Idempotent-Replayed: true`). Same intention, same effect.

### 4. The failure injection (experiment A)

Same as Demo 1: the message carries `demo.fault = PostCommitAbandon`. When the decision is ACCEPTED and that property is present, the handler abandons the message **after** the commit. The redelivery is a DUPLICATE, so the fault never fires twice.

### 5. The scoreboard

It is read from Cosmos DB and the carrier every 500 ms, not from component logs, so it shows what is really stored. **Corruption** counts business effects beyond the number of accepted operations: `max(0, reserved − accepted) + max(0, labels − accepted)`.

| Resource | Name |
| --- | --- |
| Service Bus queue | `demo3-ship-commands` (Peek-Lock, lock 1 minute, max delivery count 10, broker duplicate detection **off**) |
| Cosmos DB | database `demo3`, container `order-workflow`, partition key `/orderId` |
| Order | `NS-10482`, version 3 at reset |
| Operation IDs | `Ship:NS-10482:v3` (real), `Ship:NS-10482:v2` (stale) |
| Ports | Functions host `7103`, carrier `7203`, web client `7303` |

## What to look at in the code

For a guided tour of every project and file, see [`SOLUTION-GUIDE.md`](SOLUTION-GUIDE.md).

| File | What to look for |
| --- | --- |
| `src/Demo3.Functions/OrderDecider.cs` | The inbox check, the version check, and the transactional batch with the ETag guard. |
| `src/Demo3.Functions/ShipOrderFunction.cs` | The trigger: calls the decider, applies the failure injection, then settles the message. |
| `src/Demo3.Functions/OutboxRelay.cs` | Publishing pending outbox records to the carrier with the idempotency key. |
| `src/Demo3.Shared/Models.cs` | The order, inbox, outbox, and audit documents, and the `ShipCommand`. |
| `src/Demo3.CarrierApi/Program.cs` | The idempotent `POST /labels`. |
| `src/Demo3.Web/SnapshotPoller.cs` | How the scoreboard is computed from real state. |

## Try it yourself

- **Remove the inbox check** from `OrderDecider` (keep the batch). What stops the duplicate now? (The inbox record's ID still conflicts inside the batch.) Then also remove the inbox record from the batch and run A again.
- **Remove the version check.** Run C. A stale command is now applied.
- **Break the carrier's idempotency** (always create a new label). Run D. Labels go to 2, and *Corruption* turns red.
- **Stop the relay mid-flight.** The outbox record stays Pending; restart it, and the label appears once.

## The takeaway

We absolutely had duplicates, retries, redelivery, and stale work. What we don't have is **duplicate business state.** We didn't defeat distributed systems; we made retries, redelivery and replays safe.

Next: [Demo 4](../Demo4-Recovery/README.md) goes the other way: what to do when the damage has already happened.

## Troubleshooting

| Symptom | Fix |
| --- | --- |
| A status pill is red | Start the missing piece (check its window). Emulators: `..\Start-Emulators.ps1`. |
| "Entity not found" | `..\Start-Emulators.ps1 -RestartServiceBus` (the queue `demo3-ship-commands` must be in the emulator's config; see `..\EMULATORS.md`). |
| First experiment shows DUPLICATE | State from an earlier run. Press **Reset order**. |
| Labels stay 0 | The relay can't reach the carrier. Is the carrier window running? |
| Host fails at start with a storage error | Azurite isn't running. `Start-Demo.ps1` starts it, or run `..\scripts\Start-Azurite.ps1`. |
| Cosmos connection or certificate errors | Scheme mismatch (Windows emulator `https://`, Linux container `http://`). See `..\EMULATORS.md`, section 5. |

Presenter material (stage script, rehearsal notes, rescue plans) is in [`FACILITATOR-GUIDE.md`](FACILITATOR-GUIDE.md) and [`DEMO-SCRIPT.md`](DEMO-SCRIPT.md).
