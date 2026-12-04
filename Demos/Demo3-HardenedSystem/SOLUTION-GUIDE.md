# Demo 3 — The Hardened System — Solution guide

Part of the demos for the talk ***Idempotency, Exactly-Once, and Other Lies We Tell Ourselves***.

This document explains the Visual Studio solution behind Demo 3: what each project is, what each file does, and how the pieces fit together at runtime. You should be able to read it, open the code, and follow along without running anything.

| If you want to... | Read |
| --- | --- |
| Know what the demo shows and how to run it | [`README.md`](README.md) |
| Understand the code | **this document** |
| Present the demo | [`DEMO-SCRIPT.md`](DEMO-SCRIPT.md) and [`FACILITATOR-GUIDE.md`](FACILITATOR-GUIDE.md) |

---

## 1. The idea in one paragraph

[Demo 1](../Demo1-MessageCameBack/SOLUTION-GUIDE.md) and [Demo 2](../Demo2-CarrierAlreadyDidIt/SOLUTION-GUIDE.md) showed a naive system turning "I don't know what happened" into duplicate business effects. Demo 3 is the **same order, same queue-driven shape, same failures**, but the handler has been rebuilt so that duplicates are **recognized and absorbed**. It is *not* "exactly once". Messages are still delivered more than once, and requests are still repeated. What changes is that repeating them can no longer change the business state a second time.

Three ideas do the work:

1. **Identity.** Every command carries an `OperationId` that names the business intention ("ship order NS-10482 at version 3"). It stays the same across retries, redeliveries, and replays, whatever transport message carries it.
2. **One atomic decision.** The Function decides "can this transition happen?" inside a single Cosmos DB transaction that writes the order, an *inbox* record, an *outbox* record, and an *audit* entry together, or none of them.
3. **Safe side effects.** The carrier is outside that transaction, so the Function never calls it directly. It writes an *outbox* record, and a relay publishes it later with the `OperationId` as an `Idempotency-Key`, which the carrier honors.

## 2. The solution at a glance

The solution file is [`Demo3.HardenedSystem.slnx`](Demo3.HardenedSystem.slnx). It has two folders:

- **`/src/`**: the four projects (below).
- **`/Solution Items/`**: the three Markdown documents, `Start-Demo.ps1`, and `emulator/servicebus-entities.json`, shown in Solution Explorer for convenience.

| Project | Kind | What it is | Port |
| --- | --- | --- | --- |
| `Demo3.Shared` | Class library | The command, the Cosmos DB documents (order, inbox, outbox, audit), the label, the live-feed event, and the Cosmos client factory. | n/a |
| `Demo3.Functions` | Azure Functions app (isolated worker) | **The hardened system.** The `ShipOrder` trigger, the `OrderDecider` (the atomic decision), and the `OutboxRelay` (publishes to the carrier). | **7103** |
| `Demo3.CarrierApi` | ASP.NET Core web API | The mock carrier, now **idempotent**: honors an `Idempotency-Key`. | **7203** |
| `Demo3.Web` | ASP.NET Core web app | The presentation layer: experiment buttons, animated flow with the transaction boundary drawn on it, scoreboard, inbox/outbox lists, terminal. | **7303** |

All four target **.NET 10** with nullable reference types and implicit usings.

### Project references

```mermaid
flowchart BT
    Shared[Demo3.Shared]
    Functions[Demo3.Functions] --> Shared
    Carrier[Demo3.CarrierApi] --> Shared
    Web[Demo3.Web] --> Shared
```

The three programs reference only `Demo3.Shared`. They never reference each other; they talk over Service Bus, Cosmos DB, and HTTP.

### NuGet packages

| Package | Used by | Why |
| --- | --- | --- |
| `Microsoft.Azure.Cosmos` (3.x, floating), `Newtonsoft.Json` | Shared | The Cosmos DB SDK (and its JSON dependency, referenced explicitly). |
| `Microsoft.Azure.Functions.Worker`, `...Worker.Extensions.ServiceBus` | Functions | Isolated-worker Functions runtime and the Service Bus trigger. |
| `Azure.Messaging.ServiceBus` | Web | Sending the experiment messages. |

## 3. How the pieces fit together at runtime

```mermaid
flowchart LR
    Browser["Browser"]
    subgraph Web["Demo3.Web :7303"]
        API["Minimal API"]
        Hub["EventHub"]
        Poller["SnapshotPoller"]
    end
    SB[("Service Bus queue<br/>demo3-ship-commands")]
    subgraph Fn["Demo3.Functions :7103"]
        Trigger["ShipOrderFunction"]
        Decider["OrderDecider"]
        Relay["OutboxRelay<br/>(background service)"]
        Sink["DemoEventSink"]
    end
    subgraph Cosmos["Cosmos DB: one partition per order"]
        Docs["order · inbox · outbox · audit"]
    end
    Carrier["Demo3.CarrierApi :7203<br/>LabelStore"]

    Browser -- "POST /api/experiment/{a,b,c}" --> API
    API -- "ShipCommand" --> SB
    SB --> Trigger
    Trigger --> Decider
    Decider -- "one transactional batch" --> Docs
    Trigger -- "Complete / Abandon" --> SB
    Relay -- "query Pending outbox" --> Docs
    Relay -- "POST /labels + Idempotency-Key" --> Carrier
    Relay -- "mark Published" --> Docs
    Poller -- "read all records" --> Docs
    Poller -- "GET /labels" --> Carrier
    Trigger --> Sink
    Relay --> Sink
    Carrier -- "log lines" --> API
    Sink -- "log lines" --> API
    API --> Hub
    Poller --> Hub
    Hub -- "Server-Sent Events" --> Browser
```

As in Demo 1, the browser gets two kinds of information, and they are kept apart on purpose:

1. **Log lines** from the Function, the relay, and the carrier (what each component *says* it did).
2. **A snapshot** built by `SnapshotPoller` straight from Cosmos DB and the carrier (what is *actually stored*). The scoreboard is computed from this, never from the logs.

## 4. `Demo3.Shared`: the common vocabulary

### `Models.cs`

**Constants (`DemoDefaults`)**

| Constant | Value | Meaning |
| --- | --- | --- |
| `OrderId` | `NS-10482` | The one order used throughout. |
| `InitialVersion` | `3` | The version the order starts at after reset. |
| `OperationV3` | `Ship:NS-10482:v3` | The "real" operation: ship this order at version 3. |
| `OperationV2` | `Ship:NS-10482:v2` | An old operation, decided against version 2. Used for the stale experiment. |
| `FaultPropertyName` / `PostCommitAbandon` | `demo.fault` / `PostCommitAbandon` | The same failure injection as Demo 1. |
| `IdempotencyKeyHeader` / `ReplayedHeader` | `Idempotency-Key` / `Idempotent-Replayed` | HTTP headers between relay and carrier. |

**The command**

`ShipCommand(OrderId, OperationId, ExpectedVersion, Quantity)` is the message body. Compare it with Demo 1's `ReserveCommand(OrderId, Quantity)`. The hardened command adds two things:

- `OperationId`: *which intention is this?* Stable across retries.
- `ExpectedVersion`: *which state does the sender believe the order is in?*

**The Cosmos DB documents**

All four live in the **same container and the same logical partition** for an order (partition key `/orderId`). That is what lets one transactional batch commit them together. A `type` field distinguishes them.

| Document | Id | Purpose |
| --- | --- | --- |
| `OrderDocument` | the order ID | The business state: `Requested`, `Reserved`, **`Version`**, plus the Cosmos `_etag` used for optimistic concurrency. Every accepted transition bumps `Version`. |
| `InboxRecord` | `inbox:{operationId}` | "We have already decided this operation." Stores the `Outcome` (`ACCEPTED` or `REJECTED_STALE`), the first message ID that carried it, and the version before/after. **Because the id is derived from the operation id, creating it twice conflicts.** That conflict is what makes the claim atomic. |
| `OutboxRecord` | `outbox:{operationId}` | "This must happen next": call the carrier. `Status` is `Pending`, then `Published`; stores the resulting `LabelId` and an attempt count. |
| `AuditRecord` | random GUID | One entry per **decision**, including the ones that changed nothing. Stores `Decision` (`ACCEPTED`, `DUPLICATE`, `REJECTED_STALE`), message ID, delivery count, invocation ID, and version before/after. |

**Other types**

- `Label(LabelId, OrderId, IdempotencyKey, CreatedAt)`: a label as the carrier records it, now including the key.
- `DemoEvent`: one line of the live terminal, with `Source` (operator, function, relay, carrier, system), `Level`, `Kind`, `Text`, and optional operation ID, message ID, delivery count, versions, and label ID.

### `CosmosClientFactory.cs`

Same as Demo 1. `Create` builds a client (gateway mode and a relaxed certificate check when the endpoint is `localhost`, i.e., the emulator); `EnsureProvisionedAsync` creates the database and container, retrying while the emulator starts.

## 5. `Demo3.Functions`: the hardened system

### `ShipOrderFunction.cs`: the trigger

Same shape as Demo 1's handler: a Service Bus trigger with `AutoCompleteMessages = false` (the Function settles the message itself), and `maxConcurrentCalls: 1` in `host.json`. What differs is what happens in the middle.

Steps:

1. Parse the body into a `ShipCommand`; read the optional `demo.fault` property.
2. Log `RECEIVED` with the operation ID, expected version, delivery count, and invocation ID.
3. **Hand the command to `OrderDecider.DecideAsync`.** All business logic is there. The trigger stays thin.
4. Log the outcome: `ACCEPTED`, `DUPLICATE`, or `REJECTED_STALE`.
5. **Failure injection (experiment A).** If the outcome was `ACCEPTED` *and* the message carries `demo.fault = PostCommitAbandon`, log `INJECTED`, and **abandon** the message. This is the Demo 1 failure: state committed, Service Bus never told.
   Only the call that actually *accepted* the operation injects the fault. The redelivery is a `DUPLICATE`, so the fault cannot fire twice, and no "already fired" marker has to be stored on the order as it did in Demo 1.
6. Otherwise, `CompleteMessageAsync` and log `SETTLED`.

### `OrderDecider.cs`: the atomic decision (the heart of the demo)

`DecideAsync` answers one question: *can this business transition happen?* It loops up to 5 times (see the race case below). Each pass:

**Step 1: Have we already decided this operation?**
Look for the inbox record `inbox:{operationId}`. If it exists, the result is **DUPLICATE**. Write an audit entry and change nothing else. This applies regardless of which transport message carried the command, so it also catches an experiment B message with a brand-new message ID.

**Step 2: Is the order where this command thinks it is?**
Compare `command.ExpectedVersion` with the order's current `Version`. If they differ, the result is **REJECTED_STALE** and the order is left alone.

**Step 3: Commit everything in one transactional batch.**
A Cosmos DB `TransactionalBatch` on the order's partition, which is all-or-nothing:

| In the batch | When | Notes |
| --- | --- | --- |
| Replace the **order** (`Reserved += Quantity`, `Version + 1`) | accepted only | Guarded by `IfMatchEtag`: fails if anyone changed the order since it was read. |
| Create the **outbox** record | accepted only | "Call the carrier next." |
| Create the **inbox** record | always | Outcome `ACCEPTED` or `REJECTED_STALE`. |
| Create an **audit** entry | always | The decision, for the record. |

A stale command therefore writes only an inbox record and an audit entry; the order and outbox are untouched.

**What if the batch fails?**
A status of `Conflict` (the inbox record already exists) or `PreconditionFailed` (the order's ETag moved) means *someone else decided first*. The loop re-reads the order and decides again, which now lands on `DUPLICATE` or `REJECTED_STALE`. Any other failure throws.

**Why there are two guards.** Steps 1 and 2 are only a fast path that avoids pointless writes. **The batch is the real guard.** If two workers race on the same operation, both pass steps 1 and 2, but only one batch can create the inbox record, and only one can match the ETag. The loser gets a conflict and falls through to `DUPLICATE`.

> Service Bus and the carrier are **not** part of this transaction. That boundary is exactly why the outbox exists.

The result is a small `Decision(Outcome, VersionBefore, VersionAfter, Reserved)` record. `Outcomes` holds the three outcome strings.

### `OutboxRelay.cs`: publishing to the carrier

A `BackgroundService` is registered in the Functions host, so it runs alongside the trigger in the same process. Every **500 ms**, it:

1. Queries for outbox records with `status = 'Pending'`.
2. For each, logs `RELAY ... publishing`, then calls the carrier's `POST /labels` with **`Idempotency-Key = OperationId`**.
3. If the carrier answers with an error, it leaves the record `Pending` (it will be retried on the next pass).
4. On success, updates the record to `Published`, stores the `LabelId`, increments `Attempts`, and logs `RELAY ... marked Published`. If the carrier sets `Idempotent-Replayed: true`, the log says the carrier recognized the key.

The design property: the relay can crash after calling the carrier, or call it twice, and nothing bad happens. The next attempt sends the **same key**, and the carrier returns the **original** label. It is a deliberately small polling loop; a production system might use the Cosmos DB change feed instead.

Errors in a pass (emulator not ready, carrier down) are logged at debug level and the loop simply tries again.

### `DemoEventSink.cs`

Same idea as Demo 1: a harmless, best-effort forwarder of log lines to the web app. Events go into a bounded queue (300, oldest dropped); a background loop posts them to the `DemoEventSink` URL; failures are swallowed. It is used by both the trigger and the relay (relay lines have `Source = "relay"`).

### `Program.cs`

Registers, via dependency injection, the `CosmosClient`, the `DemoEventSink`, the `OrderDecider`, and the `OutboxRelay` as a hosted service.

### Configuration files

| File | Purpose |
| --- | --- |
| `host.json` | Log levels, `autoCompleteMessages: false`, `maxConcurrentCalls: 1`. |
| `local.settings.json` | Storage (Azurite), Service Bus and Cosmos DB connection strings (emulators), queue name `demo3-ship-commands`, database `demo3`, container `order-workflow`, `CarrierBaseUrl`, and `DemoEventSink`. `Host.LocalHttpPort` pins the host to port **7103**. |
| `local.settings.azure.sample.json` | Template with placeholders, for pointing at real Azure resources. |
| `Properties/launchSettings.json` | Passes `--port 7103` when launched from Visual Studio. `dotnet run` ignores it (the Functions SDK runs `func start`), which is why the port is also set in `local.settings.json`. |

## 6. `Demo3.CarrierApi`: the idempotent carrier

Compare with Demo 2's carrier, which created a label on every call. This one remembers keys.

### `LabelStore.cs`

An in-memory, lock-protected store with two structures: a list of labels and a dictionary mapping idempotency keys to labels. Numbers start at **901**.

`CreateOrGet(orderId, key)`:

- If the key is non-empty and already known, return the **existing** label with `Replayed = true`.
- Otherwise, create a new label, remember it under the key, and return `Replayed = false`.

### `Program.cs`

| Endpoint | What it does |
| --- | --- |
| `POST /labels` | Reads the `Idempotency-Key` header and calls `CreateOrGet`. A new label returns **`201 Created`**. A repeated key returns **`200 OK`** with `Idempotent-Replayed: true` and the **original** label. |
| `GET /labels?orderId=` | Lists labels. Used by the snapshot poller. |
| `POST /admin/reset` | Clears the labels and keys; numbering restarts at `L-901`. |
| `GET /health` | Liveness. |

### `CarrierEvents.cs`

Sends the carrier's log lines (`CREATED`, `REPLAYED`...) to the web app, best-effort, and also writes them to the carrier's own console. Events now carry the idempotency key as `OperationId`.

`appsettings.json`: URL `http://localhost:7203`; `Demo:EventSink` `http://localhost:7303/api/events`. Environment overrides use the `DEMO3_` prefix.

## 7. `Demo3.Web`: experiments, flow and scoreboard

### `Program.cs`: the endpoints

| Endpoint | What it does |
| --- | --- |
| `GET /` | The single page from `wwwroot`. |
| `GET /api/config` | Order ID, queue name, the two operation IDs, and the initial version. |
| `POST /api/reset` | Ensures the database/container exists, **deletes every document** for the order (order, inbox, outbox, audit), upserts a fresh order at **version 3** (`Requested 1`, `Reserved 0`), and resets the carrier. |
| `POST /api/experiment/{which}` (a, b or c) | Sends one `ShipCommand` to the queue, as described in the table below. |
| `POST /api/carrier/replay` | Experiment **D**. Reads the outbox record for `OperationV3` and sends the very same carrier call again with the same `Idempotency-Key`. Returns 409 if experiment A has not been run yet (no outbox record). |
| `POST /api/events` | Where the Function, relay, and carrier post their log lines. |
| `GET /api/status` | TCP-probes Service Bus, Cosmos DB, the Functions host, and the carrier (the five status pills). |
| `GET /api/stream` | The Server-Sent Events stream. |

**The experiments**

| Experiment | Command sent | Fault? | What it proves |
| --- | --- | --- | --- |
| **A. Redeliver it** | `OperationV3`, expected version 3 | yes (`PostCommitAbandon`) | The Function commits, abandons, Service Bus redelivers, and the redelivery is a **DUPLICATE**. |
| **B. Send it twice** | `OperationV3`, expected version 3, a **new** message ID | no | Business identity beats message identity: **DUPLICATE** again. |
| **C. Send old state** | `OperationV2`, expected version **2** | no | The order is at v4, so the command is **REJECTED_STALE**. |
| **D. Replay carrier call** | (not a message; an HTTP call) | n/a | The carrier returns the **original label**, not a second one. |

Each message gets a fresh GUID `MessageId`, so a "same operation" message is plainly a different transport message.

### `SnapshotPoller.cs`: the ground truth and the scoreboard

Every **500 ms**, reads:

- the order document;
- all inbox, outbox and audit records for the order (a partition-scoped query per type);
- the labels the carrier holds (`GET /labels`).

It builds one snapshot and publishes it (only if it changed). The snapshot includes a **score**:

| Tile | Computed as |
| --- | --- |
| Reserved | the order's `Reserved` |
| Labels | the number of labels at the carrier |
| Order version | the order's `Version` |
| Duplicates absorbed | audit entries with decision `DUPLICATE` |
| Stale rejected | audit entries with decision `REJECTED_STALE` |
| **Corruption** | `max(0, reserved − accepted) + max(0, labels − accepted)`, where `accepted` is the number of inbox records with outcome `ACCEPTED` |

Corruption is "business effects beyond the number of operations actually accepted". With the hardened design, it stays **0**. If you break the code (see the README's "Try it yourself"), it turns red.

### `EventHub.cs`

The same in-memory publish/subscribe object as in Demos 1 and 2: a backlog of the last 300 log lines plus the latest snapshot of each named state frame, replayed to any browser that connects, and a `Reset` that clears the backlog. Here, the one state frame is a `snapshot`.

### The live stream

| Event | Carries | Browser reaction |
| --- | --- | --- |
| `log` | A `DemoEvent` | Adds a terminal line and plays an animation step by `Kind` (`sent`, `received`, `accepted`, `duplicate`, `stale`, `injected`, `settled`, `relay-publish`, `relay-done`, `carrier-created`, `carrier-replayed`...). |
| `snapshot` | Order, inbox, outbox, audit, labels, score | Updates the scoreboard, the chips in the diagram, and the inbox/outbox lists. |
| `reset` | Nothing | Clears the visuals. |

### `wwwroot`: the page

| File | Role |
| --- | --- |
| `index.html` | Header with five status pills; controls (**Reset order**, **A Redeliver it**, **B Send it twice**, **C Send old state**, **D Replay carrier call**); an SVG flow diagram (Operator → Service Bus → Function → **a boxed "Cosmos DB · one partition · one atomic commit" region containing Order, Inbox, Audit and Outbox chips** → relay → Carrier); a **Business state** scoreboard; **Inbox** and **Outbox** lists; a debrief box; the terminal. |
| `app.js` | No dependencies. Plays an animated message token along the flow, shows a decision banner (ACCEPTED, DUPLICATE, REJECTED_STALE), flashes the chips inside the transaction boundary, renders the snapshot, and wires buttons and shortcuts (`R`, `A`, `B`, `C`, `D`, `L`). The debrief appears once the scoreboard shows at least two duplicates, one stale rejection, a replayed carrier call, one label, and zero corruption. |
| `app.css` | Styling, themes, reduced-motion support. |

Drawing the transaction boundary as a box around four records is the visual message of the demo: the things inside change together or not at all; the things outside (Service Bus, the carrier) are made safe by identity instead.

## 8. Following the experiments through the code

**A: Redeliver it**

1. `POST /api/experiment/a` sends `ShipCommand(NS-10482, Ship:NS-10482:v3, expected 3, qty 1)` with `demo.fault = PostCommitAbandon`.
2. `ShipOrderFunction` (deliveryCount 1) calls `OrderDecider`. No inbox record; expected version 3 equals actual 3. One batch commits: order → **v4, Reserved 1**, inbox `ACCEPTED`, outbox `Pending`, audit `ACCEPTED`. Log: `ACCEPTED`.
3. The trigger sees `ACCEPTED` + the fault property, logs `INJECTED`, and abandons the message.
4. Within about half a second, the **relay** finds the pending outbox record, calls the carrier with `Idempotency-Key = Ship:NS-10482:v3`, gets `201` with label `L-901`, and marks the outbox as `Published`.
5. Service Bus redelivers (deliveryCount 2). `OrderDecider` finds the inbox record: **DUPLICATE**. It writes an audit entry and nothing else. The trigger completes the message.
6. Scoreboard: Reserved 1, Labels 1, Version 4, Duplicates 1, Corruption 0.

**B: Send it twice.** A new message with the same operation ID. Inbox found: **DUPLICATE** again (Duplicates 2). Version stays 4.

**C: Send old state.** `Ship:NS-10482:v2`, expected version 2. No inbox record for this operation, but the order is at v4, so: **REJECTED_STALE**. The batch writes only an inbox record (`REJECTED_STALE`) and an audit entry. Stale rejected 1. Reserved and Version are unchanged.

**D: Replay carrier call.** The web app sends `POST /labels` with the same key. The carrier answers `200` with `Idempotent-Replayed: true` and `L-901`. Labels stay at 1.

Final scoreboard: **Reserved 1 · Labels 1 · Order version 4 · Duplicates 2 · Stale 1 · Corruption 0.**

## 9. External resources

| Resource | Name | Defined in |
| --- | --- | --- |
| Service Bus queue | `demo3-ship-commands` (Peek-Lock, 1-minute lock, max delivery count 10, **broker duplicate detection off** on purpose, so the application must cope) | `emulator/servicebus-entities.json` |
| Cosmos DB | database `demo3`, container `order-workflow`, partition key `/orderId` | Created on demand by `EnsureProvisionedAsync` |
| Azure Storage (Functions host) | Azurite | Started by `..\scripts\Start-Azurite.ps1` |
| Ports | Functions `7103`, carrier `7203`, web `7303` | `local.settings.json` (`Host.LocalHttpPort`), `appsettings.json` |

Emulator setup is in [`..\EMULATORS.md`](../EMULATORS.md).

## 10. `Start-Demo.ps1`

Checks that the Service Bus and Cosmos DB emulators are listening, starts Azurite if needed, builds the solution, then opens a window each for the carrier, the Function host (`dotnet run`, so extensions load from the build output), and the web app, and finally opens the browser at `http://localhost:7303`. It skips any component whose port is already in use. Switches include `-StartEmulators`, `-NoBrowser`, and `-NoBuild`.

## 11. Where to start reading

1. `Demo3.Functions/OrderDecider.cs`: inbox check, version check, and the transactional batch. This is the whole design.
2. `Demo3.Shared/Models.cs`: the command, and the four document types that share one partition.
3. `Demo3.Functions/ShipOrderFunction.cs`: how thin the trigger now is, and where the failure is injected.
4. `Demo3.Functions/OutboxRelay.cs`: how the carrier call becomes safe to repeat.
5. `Demo3.CarrierApi/LabelStore.cs`: the idempotency key.
6. `Demo3.Web/SnapshotPoller.cs`: how the scoreboard is computed from the real state.

Next: [Demo 4](../Demo4-Recovery/SOLUTION-GUIDE.md) asks what to do when the damage has already happened.
