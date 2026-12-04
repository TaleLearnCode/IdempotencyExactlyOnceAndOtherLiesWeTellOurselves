# Demo 2 — The Carrier Already Did It — Solution guide

Part of the demos for the talk ***Idempotency, Exactly-Once, and Other Lies We Tell Ourselves***.

This document explains the Visual Studio solution behind Demo 2: what each project is, what each file does, and how the pieces fit together at run time. You should be able to read it, open the code, and follow along without running anything.

| If you want to... | Read |
| --- | --- |
| Know what the demo shows and how to run it | [`README.md`](README.md) |
| Understand the code | **this document** |
| Present the demo | [`DEMO-SCRIPT.md`](DEMO-SCRIPT.md) and [`FACILITATOR-GUIDE.md`](FACILITATOR-GUIDE.md) |

---

## 1. The idea in one paragraph

Northstar Parts asks a shipping carrier's web API to create a shipping label for an order. The carrier **creates the label**, but its response takes 10 seconds to come back. Northstar's client is only willing to wait 5 seconds, so it gives up with a timeout. Its retry logic says "that failed, try again" and sends a second, identical request. The carrier does what it is asked and creates a **second** label. One order now has two labels.

The key point of the demo is in the first request. It did not fail. Northstar's *observation* of it failed. A timeout means "I don't know what happened", and a client that treats it as "it didn't happen" will duplicate work.

Unlike the other demos, **Demo 2 needs no emulators, no Docker, no Service Bus, and no database**. It is two small web programs talking to each other over HTTP.

## 2. The solution at a glance

The solution file is [`Demo2.CarrierAlreadyDidIt.slnx`](Demo2.CarrierAlreadyDidIt.slnx). It has two folders:

- **`/src/`**: the three projects (below).
- **`/Solution Items/`**: the three Markdown documents and `Start-Demo.ps1`, shown in Solution Explorer for convenience.

| Project | Kind | What it is | Port |
| --- | --- | --- | --- |
| `Demo2.Shared` | Class library | The few types both programs agree on: the request body, the label, header names, the live-feed event. | n/a |
| `Demo2.CarrierApi` | ASP.NET Core web API | **The carrier**: a mock label service. Creates a label on every request. Can be told to stall once. | **7202** |
| `Demo2.Web` | ASP.NET Core web app | **Northstar**: contains the naive shipping client *and* serves the demo page (buttons, sequence diagram, wait meter, terminal). | **7102** |

All three target **.NET 10**. There are **no NuGet package dependencies** beyond the framework itself.

### Project references

```mermaid
flowchart BT
    Shared[Demo2.Shared]
    Carrier[Demo2.CarrierApi] --> Shared
    Web[Demo2.Web] --> Shared
```

The carrier and the web app do not reference each other. The web app reaches the carrier only through HTTP, as a real client would.

## 3. How the pieces fit together at runtime

```mermaid
flowchart LR
    Browser["Browser<br/>(index.html + app.js)"]
    subgraph Web["Demo2.Web :7102"]
        API["Minimal API endpoints"]
        NS["NorthstarShipping<br/>(the naive client)"]
        Hub["EventHub"]
        Poller["LabelsPoller"]
    end
    subgraph Carrier["Demo2.CarrierApi :7202"]
        Endpoints["POST /labels<br/>GET /labels<br/>POST /admin/reset"]
        Store["LabelStore<br/>(in memory)"]
        Events["CarrierEvents"]
    end

    Browser -- "POST /api/ship, /api/retry, /api/reset" --> API
    API --> NS
    NS -- "POST /labels (5 s timeout)" --> Endpoints
    Endpoints --> Store
    Poller -- "GET /labels every 400 ms" --> Endpoints
    Endpoints --> Events
    Events -- "POST /api/events (log lines)" --> API
    NS --> Hub
    Poller --> Hub
    API --> Hub
    Hub -- "Server-Sent Events /api/stream" --> Browser
```

Two channels feed the browser:

1. **Log lines** come from both programs: Northstar's own lines (`REQUEST`, `TIMEOUT`, `RETRY`...) and the carrier's lines (`RECEIVED`, `COMMITTED`, `STALLING`...). The carrier posts its lines to the web app; Northstar writes its own straight to the hub.
2. **Labels the carrier really holds** come from `LabelsPoller`, which asks the carrier `GET /labels` four times a second. The big label counter is drawn from this, not from the logs. It shows what the carrier holds, not what Northstar *believes*.

## 4. `Demo2.Shared`: the common vocabulary

A single file, `Models.cs`.

| Type | Purpose |
| --- | --- |
| `DemoDefaults` | The order ID `NS-10482`, and the HTTP header names: X-Demo-Fault (asks the carrier to misbehave), the value CommitThenDelay, and X-Request-Id (a per-attempt ID used **only for logging**). |
| `CreateLabelRequest(OrderId)` | The JSON body of `POST /labels`. Note what is **not** in it: no operation ID, nothing that says which shipment this is beyond the order number. |
| `Label(LabelId, OrderId, RequestId, CreatedAt)` | A label as the carrier records it. `RequestId` is stored but never consulted. |
| `DemoEvent` | One line in the live terminal: `Source` (operator, northstar, carrier, system), `Level`, `Kind`, `Text`, plus optional `Attempt`, `LabelId` and `Ms`. `Kind` drives the animation. |

## 5. `Demo2.CarrierApi`: the carrier (deliberately not idempotent)

A minimal API with four endpoints.

| Endpoint | What it does |
| --- | --- |
| `POST /labels` | **Creates a label every time it is called.** Optionally stalls (see below). |
| `GET /labels?orderId=` | Lists the labels held. |
| `POST /admin/reset` | Forgets all labels and injected faults; numbering restarts at `L-901`. |
| `GET /health` | Simple liveness check. |

### `Program.cs`: the `POST /labels` handler

1. Read the order ID from the body (default `NS-10482`), the `X-Request-Id` header (for the logs), and the optional `X-Demo-Fault` header.
2. Log `RECEIVED`.
3. **Create the label.** From this point, the work is done. The carrier has done what it was asked to do. Log `COMMITTED`.
4. **If** the fault header is `CommitThenDelay` **and** this is the first time this fault has been requested for this order:
   - log `STALLING` and wait `Carrier:StallMs` (default **10,000 ms**);
   - deliberately **ignore** that the client may have disconnected. The wait is not tied to the request's cancellation. This mirrors real servers: a client hanging up does not undo work that has already committed;
   - After the wait, if the client has indeed gone, log `RESPONSE LOST` and return status 499. The response goes nowhere.
5. Otherwise, log `RESPONDED` and return `201 Created` with the label.

Because the stall fires **once per order**, the retry is answered immediately and cleanly, which keeps the demo short.

The carrier has nothing wrong with it. The design flaw the demo points at is in the *protocol*: nothing in the request lets the carrier recognize a repeat.

### `LabelStore.cs`

The carrier's "database": a lock-protected in-memory list.

- `Create` adds a label with the next number. Numbers start at **901** so the screen matches the slides (`L-901`, then `L-902`).
- `TryFireFault` returns true only the first time a given `(order, fault)` pair is seen. That is how "stall once" is implemented.
- `List` returns the labels, optionally filtered by order.
- `Reset` clears everything.

### `CarrierEvents.cs`

Sends the carrier's log lines to the web app so they show in the browser terminal. It is built to be harmless:

- `Emit` always prints to the carrier's own console, and, if an event sink URL is configured (`Demo:EventSink`), queues the event.
- A background loop posts queued events to the web app. Any failure is swallowed; a full queue drops the oldest events.

The carrier behaves identically whether or not the web page is open.

### Configuration

`appsettings.json` sets the URL (`http://localhost:7202`), `Carrier:StallMs` (10000), and `Demo:EventSink` (`http://localhost:7102/api/events`). Overrides: an optional `appsettings.local.json`, or environment variables prefixed `DEMO2_` (for example `DEMO2_Carrier__StallMs=8000`).

## 6. `Demo2.Web`: Northstar and the demo page

This project plays two roles: the **naive client** (the code the demo is about) and the **presentation layer**.

### `NorthstarShipping.cs`: the naive client (the heart of the demo)

Holds a list of `Attempt` objects (number, request ID, start time, outcome of `pending | created | timeout | error`, label ID, elapsed ms), and exposes four operations.

| Method | What it does |
| --- | --- |
| `ResetAsync` | Clears Northstar's attempts, tells the hub to reset the browser, and calls the carrier's `/admin/reset`. |
| `SendAsync(injectFault)` | The first request. When `injectFault` is true, adds `X-Demo-Fault: CommitThenDelay`. |
| `RetryAsync` | Allowed only if the last attempt timed out. Logs a `RETRY` line, waits the backoff (default **1,000 ms**), then sends a **brand-new** request with no fault header. |
| `CanRetry` | True when there is at least one attempt and the last one timed out. The page uses it to enable the **Naive retry** button. |

The private `AttemptAsync` is where the lesson lives:

1. Generate a new 8-character `requestId` and record a new `Attempt`.
2. Log `REQUEST`, saying how long it will wait.
3. Build `POST /labels` with the `X-Request-Id` header (and the fault header if requested).
4. Send it with a `CancellationTokenSource` set to the timeout (default **5,000 ms**). The `HttpClient` itself has an infinite timeout, so this is the only one in play.
5. **On success:** record `created` and the label ID; log `RESPONSE`.
6. **On cancellation by the timeout:** record `timeout`; log `TIMEOUT ... Did it work? We cannot tell.`
7. **On any other exception:** record `error`.
8. Publish the attempts to the browser (`PublishState`).

Why it is naive, in general terms:

- It treats "no answer" as "failure" and responds by trying again.
- The retry is a **new request**. The `X-Request-Id` changes on every attempt (on purpose, to show it is not an identity), and the carrier does not look at it anyway.
- Nothing in the request says "this is the same shipment as before". The carrier cannot tell a retry from a second shipment.

### `LabelsPoller.cs`: the ground truth

A background loop, every **400 ms**: `GET /labels?orderId=NS-10482` on the carrier; build `{ reachable, labels }`; publish it to the hub as a `labels` frame if it changed. If the carrier is down, it publishes `reachable: false` rather than failing.

### `EventHub.cs`: fan-out to browsers

An in-memory publish/subscribe object.

- Keeps a backlog of the last 300 log lines and the **latest** snapshot of each named state frame (`labels`, `state`).
- A browser that connects (or refreshes) immediately receives the backlog and the current snapshots, so the page is never blank.
- `Reset` clears the backlog and tells browsers to wipe their visuals.

### `Program.cs`: the endpoints

| Endpoint | What it does |
| --- | --- |
| `GET /` | Serves the single page from `wwwroot`. |
| `GET /api/config` | Returns the order ID, timeout, and carrier URL. |
| `POST /api/reset` | Calls `NorthstarShipping.ResetAsync`. |
| `POST /api/ship?fault=` | Calls `SendAsync`. `fault=none` makes a clean request; anything else injects the stall. **Returns when the attempt finishes** (a response or a timeout), so for the failure case the browser request takes about 5 seconds. |
| `POST /api/retry` | Calls `RetryAsync`. Returns `409 Conflict` if the last attempt did not time out. |
| `POST /api/events` | Where the carrier posts its log lines, which are republished to browsers. |
| `GET /api/status` | TCP-probes the carrier; drives the status pill. |
| `GET /api/stream` | The Server-Sent Events stream. |

Configuration comes from `appsettings.json` (`Urls`, `Carrier:BaseUrl`, `Northstar:TimeoutMs`, `Northstar:RetryBackoffMs`), an optional `appsettings.local.json`, and `DEMO2_` environment variables.

### The live stream

Server-Sent Events is a one-way push from server to browser over an ordinary HTTP response. Frames have a name and a JSON payload:

| Event | Carries | Browser reaction |
| --- | --- | --- |
| `log` | A `DemoEvent` | Adds a terminal line and plays an animation step based on `Kind`. |
| `labels` | What the carrier holds | Updates the **Labels at the carrier** counter and list. |
| `state` | Northstar's attempts, the timeout, and `canRetry` | Updates **Northstar's attempts** and enables or disables **Naive retry**. |
| `reset` | Nothing | Clears the diagram, meter and terminal marks. |

A heartbeat comment every 15 seconds keeps the connection alive.

### `wwwroot`: the page

| File | Role |
| --- | --- |
| `index.html` | Layout: status pill, controls (**Reset order**, **Send ship request**, **Naive retry**, **Send clean**), a **wait meter**, an SVG sequence diagram with a lane for Northstar and one for the carrier, the **Labels at the carrier** card, **Northstar's attempts**, a debrief box and the terminal. |
| `app.js` | No dependencies. Handles each log `Kind` (`request`, `committed`, `stalling`, `timeout`, `retry-wait`, `response`, `reset-done`) by drawing arrows and notes on the sequence diagram and driving the meter. The meter fills toward the timeout when a request starts, turns red on timeout, and is the visual for "waiting while not knowing". Also wires buttons and keyboard shortcuts (`R`, `S`, `T`, `C`, `L`), polls `/api/status`, and handles light/dark/system themes. |
| `app.css` | Styling, including themes and reduced-motion support. |

The sequence diagram is built dynamically. New arrows (request, response, "response lost") are appended as events arrive, which is why it reads like a real sequence diagram of the run rather than a static picture.

## 7. Following one run through the code

**Failure run (press `S`, then `T`):**

1. Browser `POST /api/ship` → `NorthstarShipping.SendAsync(true)` → `AttemptAsync`. Attempt #1 is recorded as `pending`; the meter starts filling; `REQUEST #1` is logged.
2. The carrier's `POST /labels` runs: `RECEIVED`, then the label **`L-901` is created** (`COMMITTED`, which the browser shows on the carrier side), then, because of the fault header, `STALLING`: the response is held for 10 s.
3. After 5 s Northstar's token fires. The pending HTTP call is cancelled; attempt #1 becomes `timeout`; `TIMEOUT #1` is logged and the meter goes red. `canRetry` becomes true, so **Naive retry** lights up.
4. `LabelsPoller` has already shown **1** label. The label exists even though Northstar has no idea.
5. Browser `POST /api/retry` → `RetryAsync`: `RETRY` is logged, one second passes, and a new `AttemptAsync` sends `POST /labels` with a fresh request id and no fault header.
6. The carrier creates **`L-902`** and answers `201`. Attempt #2 is `created`.
7. Later (about 10 s after step 2) the first request's stall ends. The carrier sees the client is gone and logs `RESPONSE LOST`.
8. The counter shows a red **2**: one order, two labels.

**Clean run (press `C`):** no fault header, so the carrier answers immediately. One label, one attempt, everything green. The same code looks perfect until something is slow.

## 8. Settings that change the demo

| Setting | Default | Where |
| --- | --- | --- |
| Client timeout | 5000 ms | `Demo2.Web/appsettings.json` → `Northstar:TimeoutMs` |
| Retry backoff | 1000 ms | `Northstar:RetryBackoffMs` |
| Carrier stall | 10000 ms (must be **longer** than the timeout) | `Demo2.CarrierApi/appsettings.json` → `Carrier:StallMs` |
| Ports | web 7102, carrier 7202 | `Urls` in each `appsettings.json` |

If `TimeoutMs` is raised above `StallMs`, the "failure" disappears: the response arrives in time. The README's "Try it yourself" section uses this to make the point that a longer timeout only makes the window smaller.

## 9. `Start-Demo.ps1`

Builds the solution with `dotnet build`, starts the carrier and the web app each in its own PowerShell window (`dotnet run --no-build`), waits for both ports, and opens the browser at `http://localhost:7102`. It skips starting either one if its port is already in use. Switches include `-NoBrowser` and `-NoBuild`. It does not check for emulators because none are needed.

## 10. Where to start reading

1. `Demo2.Web/NorthstarShipping.cs`: the timeout, then a brand-new request with nothing tying it to the first.
2. `Demo2.CarrierApi/Program.cs`: `POST /labels` creates a label every time; the commit-then-stall fault.
3. `Demo2.CarrierApi/LabelStore.cs`: where the labels live and how "once per order" works.
4. `Demo2.Web/LabelsPoller.cs`: how the page shows what the carrier really holds.
5. Everything else (hub, sink, page) makes the failure visible without changing it.

For the fix, see [Demo 3](../Demo3-HardenedSystem/SOLUTION-GUIDE.md): the retry carries an `Idempotency-Key`, and the carrier returns the original label for a repeated key.
