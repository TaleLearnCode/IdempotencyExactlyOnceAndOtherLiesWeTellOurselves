# Demo 1 — The Message Came Back — Solution guide

Part of the demos for the talk ***Idempotency, Exactly-Once, and Other Lies We Tell Ourselves***.

This document explains the Visual Studio solution behind Demo 1: what each project is, what each file does, and how the pieces fit together at runtime. You should be able to read it, open the code, and follow along without running anything.

| If you want to... | Read |
| --- | --- |
| Know what the demo shows and how to run it | [`README.md`](README.md) |
| Understand the code | **this document** |
| Present the demo | [`DEMO-SCRIPT.md`](DEMO-SCRIPT.md) and [`FACILITATOR-GUIDE.md`](FACILITATOR-GUIDE.md) |

---

## 1. The idea in one paragraph

An Azure Function receives a message from an Azure Service Bus queue. The message says "reserve one unit of inventory for order `NS-10482`". The Function writes the reservation to Cosmos DB, then tells Service Bus the message is finished. The demo makes the Function **skip that last step on purpose** after the database write has already committed. Service Bus never hears that the work was done, so it delivers the message again. The Function runs the same code a second time and reserves a second unit. Nothing in the solution is broken: the handler was simply never written to cope with a message arriving twice.

Everything else in the solution exists to **cause that failure on demand** and **make it visible** to an audience.

## 2. The solution at a glance

The solution file is [`Demo1.MessageCameBack.slnx`](Demo1.MessageCameBack.slnx). It has two folders:

- **`/src/`**: the four projects (below).
- **`/Solution Items/`**: files that are not code but are shown in Solution Explorer for convenience: the three Markdown documents, `Start-Demo.ps1`, and `emulator/servicebus-entities.json`.

| Project | Kind | What it is | Runs on |
| --- | --- | --- | --- |
| `Demo1.Shared` | Class library | Types and helpers used by every other project: the message, the order document, the live-feed event, the Cosmos DB client factory. | (not run on its own) |
| `Demo1.Functions` | Azure Functions app (isolated worker) | **The system under test.** Contains the naive handler `NaiveReserve`. | Port **7101** |
| `Demo1.Web` | ASP.NET Core web app | **The presentation layer.** Serves the page with the buttons, animation, counter, and terminal. Sends messages to Service Bus and watches Cosmos DB. | Port **7201** |
| `Demo1.Console` | Console app | A command-line alternative to the web page: `reset`, `send`, `watch`, `show`. Also used by `Start-Demo.ps1` to seed the order. | n/a |

All four target **.NET 10** with nullable reference types and implicit usings enabled.

### Project references

```mermaid
flowchart BT
    Shared[Demo1.Shared]
    Functions[Demo1.Functions] --> Shared
    Web[Demo1.Web] --> Shared
    Console[Demo1.Console] --> Shared
```

`Demo1.Functions`, `Demo1.Web` and `Demo1.Console` each reference `Demo1.Shared`. They do **not** reference each other. They communicate over the network (Service Bus, Cosmos DB, and a small HTTP call), exactly as separate services would in production.

### NuGet packages

| Package | Used by | Why |
| --- | --- | --- |
| `Microsoft.Azure.Cosmos` (3.x, floating) | Shared | The Cosmos DB SDK. |
| `Newtonsoft.Json` | Shared | Referenced explicitly because the Cosmos DB SDK depends on it. |
| `Microsoft.Azure.Functions.Worker`, `...Worker.Extensions.ServiceBus` | Functions | The isolated-worker Functions runtime and the Service Bus trigger. |
| `Azure.Messaging.ServiceBus` | Web, Console | Sending messages to the queue. |
| `Microsoft.Extensions.Configuration.*` | Console | Reading `appsettings.json` and environment variables (the web app gets these for free). |

## 3. How the pieces fit together at runtime

```mermaid
flowchart LR
    Browser["Browser<br/>(index.html + app.js)"]
    subgraph Web["Demo1.Web :7201"]
        API["Minimal API endpoints"]
        Hub["EventHub"]
        Poller["OrderPoller"]
    end
    SB[("Service Bus queue<br/>demo1-fulfillment-naive")]
    subgraph Fn["Demo1.Functions :7101"]
        Handler["NaiveReserveFunction"]
        Sink["DemoEventSink"]
    end
    DB[("Cosmos DB<br/>order NS-10482")]

    Browser -- "POST /api/send, /api/reset" --> API
    API -- "send ReserveCommand" --> SB
    SB -- "deliver (Peek-Lock)" --> Handler
    Handler -- "read, then replace order" --> DB
    Handler -- "Complete / Abandon" --> SB
    Handler --> Sink
    Sink -- "POST /api/events (log lines)" --> API
    Poller -- "read order every 400 ms" --> DB
    API --> Hub
    Poller --> Hub
    Hub -- "Server-Sent Events /api/stream" --> Browser
```

There are **two separate channels** feeding the browser, and the difference matters:

1. **Log lines** come from the Function. It posts them to the web app (`DemoEventSink`), which republishes them to the browser. This is what the Function *says* it did.
2. **Order state** comes from `OrderPoller`, which reads the order document straight out of Cosmos DB. This is what is *actually stored*. The big Reserved counter and the attempts list are drawn from this channel, not from the logs.

That split is deliberate. The counter cannot be fooled by a log line.

## 4. `Demo1.Shared`: the common vocabulary

### `Models.cs`

| Type | Purpose |
| --- | --- |
| `DemoDefaults` | Constants: the order ID `NS-10482`, the name of the fault property (demo.fault), and its value (`PostCommitAbandon`). |
| `ReserveCommand(OrderId, Quantity)` | The **message body** sent over Service Bus. "Reserve this many units for this order." |
| `OrderDocument` | The Cosmos DB document for the order. Fields: `Requested`, `Reserved`, `FaultsFired` (which faults have already been injected), `Attempts` (one entry per delivery), `UpdatedAt`. Partition key is `/orderId`. |
| `AttemptRecord` | One entry in `Attempts`: the delivery count, the Function invocation ID, the message ID, the time, and an outcome string such as "Committed; settlement withheld". |
| `DemoEvent` | One line in the live terminal: who said it (`Source`), how serious (`Level`), what happened (`Kind`), the text, and optional extras (delivery count, reserved count, IDs). `Kind` is what drives the animation in the browser. |

The order is deliberately minimal. It shows two numbers (`Requested` and `Reserved`) and a list of deliveries.

### `CosmosClientFactory.cs`

- **`Create(connectionString)`** builds a `CosmosClient` using camelCase JSON. If the connection string points to a loopback address (`localhost`), it assumes the **local emulator**, switches to gateway mode, and accepts the emulator's self-signed certificate. Against real Azure, it uses the SDK defaults.
- **`EnsureProvisionedAsync(...)`** creates the database and container if they do not exist, retrying for up to about a minute while the emulator is still starting. This is why the demo works on a fresh machine without any manual database setup.
- A private `IsEmulator` helper parses the connection string for `AccountEndpoint=` and checks `uri.IsLoopback`.

## 5. `Demo1.Functions`: the system under test

This is the project the demo is about.

### `NaiveReserveFunction.cs` (the heart of the demo)

The `Run` method is triggered by a message arriving on the queue:

```csharp
[ServiceBusTrigger("%DemoQueue%", Connection = "ServiceBusConnection", AutoCompleteMessages = false)]
```

Two details in that attribute matter:

- `%DemoQueue%` and `ServiceBusConnection` are read from settings, so the queue name and connection are not hard-coded.
- **`AutoCompleteMessages = false`** means the Function, not the framework, decides when the message is settled. (`host.json` repeats this and also sets `maxConcurrentCalls: 1` so only one message is processed at a time, which keeps the demo easy to follow.)

What `Run` does, step by step:

1. **Parse** the message body into a `ReserveCommand`, and read the optional `demo.fault` application property.
2. **Log** a `RECEIVED` line (to the Function's own log and to the live feed), including `deliveryCount` and the invocation ID. These two values are how the audience sees that it is the *same message* handled by a *different invocation*.
3. **Read** the order document from Cosmos DB.
4. **Decide whether to inject the fault.** The fault is injected only if the message asked for it *and* the order's `FaultsFired` list does not already contain it. That second condition is what makes the fault fire **once**, so the redelivery goes through normally.
5. **The naive part.** Apply a *relative* update to the document: `order.Reserved += command.Quantity`. Add an `AttemptRecord`. If the fault is being injected, also record it in `FaultsFired`.
6. **Commit** with `ReplaceItemAsync`. Log `COMMITTED`.
7. **Settle:**
   - If the fault is being injected: log `INJECTED` and call **`AbandonMessageAsync`**. To Service Bus, this looks identical to a crash or a lost lock: "delivered, never completed".
   - Otherwise: call **`CompleteMessageAsync`** and log `SETTLED`.

Why this is wrong, in general terms: step 5 has no memory. Nothing in the handler can tell "this is the first time I have seen this request" from "I already did this". There is no operation ID, no record of work already done, and no version check. A repeat of the message is therefore indistinguishable from a new instruction, and the update is applied again.

> The code is intentionally the handler "most teams ship". The comments in the file say so, and the class is named `Naive...` as a hint.

### `DemoEventSink.cs`

Forwards log lines to the web app so they appear in the browser terminal. It is built to be **harmless**:

- `Emit` just writes into a bounded in-memory queue (200 entries; the oldest are dropped if it fills).
- A background loop started in the constructor reads the queue and does an HTTP `POST` of each event to the URL in the `DemoEventSink` setting.
- Any failure (web app not running, restarting, slow) is swallowed. There is a 2-second HTTP timeout.
- If the setting is empty, the sink does nothing.

So the demo behaves identically whether or not the web page is open. Presentation never affects the thing being demonstrated.

### `Program.cs`

The Functions host entry point. It builds the host with `FunctionsApplication.CreateBuilder` and registers two singletons through dependency injection:

- the `CosmosClient` (created by `CosmosClientFactory` from the `CosmosConnection` setting);
- the `DemoEventSink`.

`NaiveReserveFunction` receives both through its constructor, along with an `ILogger`.

### Configuration files

| File | Purpose |
| --- | --- |
| `host.json` | Functions host settings: log levels, `autoCompleteMessages: false`, `maxConcurrentCalls: 1`. |
| `local.settings.json` | The settings the Function reads at runtime: storage (UseDevelopmentStorage=true, i.e., Azurite), the Service Bus and Cosmos DB connection strings (pointing at the emulators), the queue name, the database and container names, and the `DemoEventSink` URL. `Host.LocalHttpPort` pins the host to port **7101**. |
| `local.settings.azure.sample.json` | A template with placeholders, for pointing the demo at real Azure resources instead of the emulators. |
| `Properties/launchSettings.json` | Passes `--port 7101` when launched from Visual Studio. `dotnet run` ignores it (the Functions SDK runs `func start`), which is why the port is also set in `local.settings.json`. |

The `.csproj` uses the `Azure.Functions.Sdk` project SDK and copies `host.json` and `local.settings.json` to the output folder. `local.settings.json` is excluded from publishing.

## 6. `Demo1.Web`: the presentation layer

An ASP.NET Core app using the *minimal API* style. It does four jobs: serve the page, let the presenter trigger actions, receive log lines from the Function, and push live updates to the browser.

### `Program.cs`: the endpoints

| Endpoint | What it does |
| --- | --- |
| `GET /` | Serves the single page from `wwwroot` (`UseDefaultFiles` + `UseStaticFiles`). |
| `GET /api/config` | Returns the order ID, queue name, and Function port, so the page can display them. |
| `POST /api/reset` | Clears the browser view, makes sure the Cosmos DB database/container exists, and **upserts** a fresh order: `Requested = 1`, `Reserved = 0`, no attempts, no faults fired. |
| `POST /api/send?fault=` | Builds a `ReserveCommand(NS-10482, 1)`, wraps it in a `ServiceBusMessage`, and sends it. Unless `fault=none`, it adds the application property `demo.fault = PostCommitAbandon`. **This is where the failure is requested.** |
| `POST /api/events` | Where the Function posts its log lines. They are handed to the `EventHub`. |
| `GET /api/status` | Opens a TCP connection to Service Bus, Cosmos DB, and the Functions port, and reports which are reachable. Drives the green/red pills at the top of the page. |
| `GET /api/stream` | The **Server-Sent Events** stream (see below). |

Startup also reads configuration from `appsettings.json`, an optional `appsettings.local.json`, and environment variables prefixed `DEMO1_`. A small `Require` helper refuses to start if a needed value is missing or still a `<placeholder>`.

### `EventHub.cs`: fan-out to browsers

A small in-memory publish/subscribe object.

- Every browser that opens `/api/stream` becomes a *subscriber* with its own channel.
- `Publish` / `Log` adds a log line to a backlog (the last 300) and broadcasts it to every subscriber.
- `PublishOrder` stores the **latest order snapshot** and broadcasts it.
- `Reset` clears the backlog and tells browsers to wipe their visuals.
- When a new browser connects (or one refreshes), `Subscribe` hands it the backlog plus the latest order snapshot, so the page is never blank.

### The live stream (`/api/stream`)

Server-Sent Events is a simple one-way push from server to browser over a normal HTTP response. Each message has a name and a JSON payload:

| Event name | Carries | Browser reaction |
| --- | --- | --- |
| `log` | A `DemoEvent` | Adds a line to the terminal and, depending on `Kind`, plays an animation step. |
| `order` | The order snapshot (or `exists: false`) | Updates the Reserved counter and attempts list. |
| `reset` | Nothing | Clears animation, counters, and marks. |

The endpoint also sends a comment line every 15 seconds as a heartbeat so nothing times the connection out.

### `OrderPoller.cs`: the ground truth

A `BackgroundService` that loops every **400 ms**:

1. Read the order document from Cosmos DB.
2. Serialize it as `{ exists: true, order }` (or `{ exists: false }` if not found).
3. If the JSON differs from the previous poll, publish it to the hub.

It ignores transient errors (emulator still starting) because the status pills already tell the audience about connectivity. This is what makes the Reserved counter honest: it shows the document, not a log message.

### `wwwroot`: the page

| File | Role |
| --- | --- |
| `index.html` | The layout: header with status pills, a control bar (**Reset order**, **Send message + inject failure**, **Send clean**), an SVG diagram (operator, queue, function, Cosmos DB), the Reserved card, the delivery attempts list, a debrief box, and the terminal. |
| `app.js` | No dependencies. Opens the SSE stream, handles each `log` event by `Kind` (`sent`, `received`, `committed`, `injected`, `settled`, ...), plays the animated message token along the diagram paths, renders the order panel, wires the buttons and keyboard shortcuts (`R`, `S`, `C`, `L`), polls `/api/status`, and handles the light/dark/system theme. Animation steps are queued, so they play in order even if events arrive in a burst. |
| `app.css` | Styling, including light and dark themes and reduced-motion support. |

Key behaviors worth knowing:

- The **Reserved** card turns red and shows the warning line when `reserved > requested`.
- The **debrief** box appears only when the counter is over, *and* the last message has been settled, i.e., at the end of the story.
- Each log `Kind` maps to one animation step: `received` moves the token from the queue to the Function and shows a `deliveryCount` badge; `committed` moves it to the database; `injected` draws a red X where `Complete` should have happened and sends the token back to the queue; `settled` draws a green check.

## 7. `Demo1.Console`: the command-line operator

A single `Program.cs` using top-level statements. It reads `appsettings.json` (the emulator defaults), then `appsettings.local.json`, then `DEMO1_`-prefixed environment variables.

| Command | What it does |
| --- | --- |
| `reset [orderId]` | Ensures the database/container exists and upserts the order with `Requested = 1`, `Reserved = 0`. |
| `send [orderId] [--fault none\|PostCommitAbandon]` | Sends a `ReserveCommand` to the queue. Fault defaults to `PostCommitAbandon`. |
| `watch [orderId]` | Redraws a text dashboard every 500 ms until Ctrl+C. |
| `show [orderId]` | Draws the dashboard once. |

The dashboard prints Requested, Reserved (green normally, **red** if over), the faults fired, and a table of delivery attempts. When over, it adds a line such as "one logical order, 2 business effects".

`appsettings.azure.sample.json` is the template for pointing the console at real Azure resources.

It does the same logical work as the web page's buttons, so it is a useful second reading of "what does reset/send actually do?" without any web plumbing in the way. `Start-Demo.ps1` also runs `reset` from it before opening the other windows.

## 8. Following one run through the code

**Failure run (press `S`):**

1. Browser `POST /api/send` → `Demo1.Web/Program.cs` sends a message with `demo.fault = PostCommitAbandon`; the hub logs `SENT`. The browser animates the token into the queue.
2. Service Bus delivers it to `NaiveReserveFunction.Run` with `DeliveryCount = 1`. The Function logs `RECEIVED` (also posted to the browser).
3. The handler reads the order, sees the fault was requested and not yet fired, sets `Reserved = 1`, records attempt 1 ("Committed; settlement withheld") and `FaultsFired = [PostCommitAbandon]`, and writes the document. `COMMITTED`.
4. The handler calls `AbandonMessageAsync` and returns. `INJECTED`.
5. Meanwhile, `OrderPoller` sees the document change and pushes `Reserved = 1` to the browser.
6. Service Bus redelivers the message (`DeliveryCount = 2`, new invocation ID). `RECEIVED` again.
7. The handler reads the order, sees the fault has already fired, so this time no injection. It does `Reserved += 1` → **2**, records attempt 2 ("Committed; completed"), and writes the document.
8. The handler calls `CompleteMessageAsync`. `SETTLED`.
9. `OrderPoller` pushes `Reserved = 2`. The counter goes red.

**Clean run (press `C`):** the message has no fault property. Steps 1–3 happen, but the handler completes the message immediately. One delivery, `Reserved = 1`, everything green. It looks correct, which is the point: the bug only shows when something goes wrong in the gap between commit and settlement.

## 9. External resources and where they are defined

| Resource | Name | Defined in |
| --- | --- | --- |
| Service Bus queue | `demo1-fulfillment-naive` (Peek-Lock, 1-minute lock, max delivery count 10) | `emulator/servicebus-entities.json`; combined into the shared emulator's config by `..\scripts\Update-ServiceBusConfig.ps1` |
| Cosmos DB database/container | `demo1` / `order-workflow`, partition key `/orderId` | Created on demand by `CosmosClientFactory.EnsureProvisionedAsync` |
| Azure Storage (for the Functions host) | Azurite, `UseDevelopmentStorage=true` | Started by `..\scripts\Start-Azurite.ps1` |
| Ports | Functions `7101`, web `7201` | `local.settings.json` (`Host.LocalHttpPort`), `appsettings.json` |

Emulator setup and the shared infrastructure are described in [`..\EMULATORS.md`](../EMULATORS.md).

## 10. `Start-Demo.ps1`

The script ties it together for a presenter: checks that the Service Bus and Cosmos DB emulators are listening, starts Azurite if needed, builds the solution, and runs `Demo1.Console reset`, then opens one window for the Function host (`dotnet run`, so extensions load from the build output) and one for the web app, and finally opens the browser. Switches: `-StartEmulators`, `-NoWeb`, `-NoBrowser`, `-Console` (also opens the `watch` dashboard), `-NoWatch`, `-NoBuild`.

## 11. Where to start reading

1. `Demo1.Functions/NaiveReserveFunction.cs`: the whole lesson is in this one method.
2. `Demo1.Shared/Models.cs`: what the message and the order look like.
3. `Demo1.Web/Program.cs` (`/api/send`): how the failure is requested.
4. `Demo1.Web/OrderPoller.cs`: how the page can be trusted.
5. Everything else is supporting cast: the sink, hub, and page make the failure visible but do not change it.
