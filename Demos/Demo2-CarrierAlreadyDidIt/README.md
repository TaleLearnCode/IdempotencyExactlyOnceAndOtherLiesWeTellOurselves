# Demo 2 — The Carrier Already Did It

Part of the demos for the talk ***Idempotency, Exactly-Once, and Other Lies We Tell Ourselves***.

**The question this demo answers:** *What does a timeout mean, and what does a naive retry do?*

**Short answer:** a timeout means *"I don't know."* If you treat it as a failure and retry, a carrier that already did the work will do it again. One order ends up with two shipping labels.

This demo needs **no emulators** and no Docker. It is two .NET programs.

---

## The story

Northstar Parts asks a carrier's API for a shipping label for order `NS-10482`. The carrier **creates the label**, but its response takes longer than Northstar is willing to wait. Northstar's client times out. Its retry logic says, "That failed, try again," and sends the request a second time. The carrier does exactly what it is asked: it creates another label.

## What you will see

1. Northstar sends `POST /labels`. A **wait meter** starts filling toward a 5-second timeout.
2. The carrier **commits label L-901**, then holds its response back for 10 seconds. The label counter shows **1**.
3. The meter hits 5 seconds. Northstar logs **TIMEOUT**. It does not know whether the label was created.
4. You press **Naive retry**. Northstar sends a second request. The carrier creates **L-902**.
5. The counter shows a red **2**. One order, two labels.

The page shows this as a sequence diagram between Northstar and the carrier, the wait meter, a counter of the labels the carrier actually holds, a list of Northstar's attempts, and a live terminal.

## Run it yourself

### Prerequisites

The .NET 10 SDK and PowerShell. Nothing else.

### Start

From the `Demos` folder:

```powershell
.\Demo2-CarrierAlreadyDidIt\Start-Demo.ps1
```

It builds, starts the carrier (port 7202) and Northstar's web client (port 7102) in their own windows, and opens **http://localhost:7102**.

### Walk through it

1. Press **Reset order** (`R`).
2. Press **Send ship request** (`S`). Watch the carrier side: *creates L-901* appears **before** Northstar's timeout. The effect happened; Northstar can't see it.
3. When the meter turns red, press **Naive retry** (`T`).
4. Look at the labels card: **2**. Look at the attempts list: attempt 1 timed out, attempt 2 succeeded.
5. Press **Reset order**, then **Send clean** (`C`). With no stall, the same code looks perfect.

Keyboard: `R` reset, `S` send, `T` retry, `C` clean run, `L` clear the terminal.

## How it works

```mermaid
sequenceDiagram
    participant N as Northstar (naive client)
    participant C as Carrier API
    N->>C: POST /labels (attempt 1, X-Demo-Fault: CommitThenDelay)
    C->>C: create label L-901 (committed)
    Note over C: holds the 201 response back for 10 s
    Note over N: gives up after 5 s: TIMEOUT. Outcome unknown.
    N->>C: POST /labels (attempt 2, "just try again")
    C->>C: create label L-902 (committed)
    C-->>N: 201 Created L-902
    Note over C,N: L-901 and L-902 both exist for one order
```

### The carrier

[`src/Demo2.CarrierApi/Program.cs`](src/Demo2.CarrierApi/Program.cs) is a small ASP.NET Core minimal API. `POST /labels` **creates a label every time it is called**. With the header `X-Demo-Fault: CommitThenDelay`, it creates the label first, then sleeps for 10 seconds before responding. That stall happens **once** per order, so the retry is answered immediately. The carrier does nothing wrong: it finished the work it was given. Real servers behave this way: a client disconnecting does not undo committed work.

### Northstar's naive client

[`src/Demo2.Web/NorthstarShipping.cs`](src/Demo2.Web/NorthstarShipping.cs) sends the request with a 5-second timeout. On a timeout, it waits 1 second and sends a **new** request. Each attempt has a different `X-Request-Id` (for the logs), but the carrier does not use it to recognize repeats, and there is no operation identity. The retry cannot say "this is the same shipment".

### Where the page's data comes from

- The terminal shows the real log lines from both programs.
- The **labels counter** is read from the carrier's `GET /labels` every 400 ms: what the carrier actually holds, not what Northstar believes.

### Settings

| Setting | Default | Where |
| --- | --- | --- |
| Client timeout | 5000 ms | `src/Demo2.Web/appsettings.json` → `Northstar:TimeoutMs` |
| Retry backoff | 1000 ms | `Northstar:RetryBackoffMs` |
| Carrier stall | 10000 ms (must be longer than the timeout) | `src/Demo2.CarrierApi/appsettings.json` → `Carrier:StallMs` |
| Ports | web 7102, carrier 7202 | `Urls` in each `appsettings.json` |

Override any of these in an `appsettings.local.json` next to the file, or with environment variables such as `DEMO2_Northstar__TimeoutMs=3000`.

### No web page? Use PowerShell

```powershell
Invoke-RestMethod -Method Post http://localhost:7202/admin/reset

# first request: the carrier commits, then stalls; we give up after 5 s
try {
  Invoke-RestMethod -Method Post http://localhost:7202/labels -ContentType application/json `
    -Body '{"orderId":"NS-10482"}' -Headers @{ 'X-Demo-Fault' = 'CommitThenDelay' } -TimeoutSec 5
} catch { "TIMEOUT: $($_.Exception.Message)" }

# the naive retry
Invoke-RestMethod -Method Post http://localhost:7202/labels -ContentType application/json -Body '{"orderId":"NS-10482"}'

# what the carrier actually holds: L-901 and L-902
Invoke-RestMethod "http://localhost:7202/labels?orderId=NS-10482"
```

## What to look at in the code

For a guided tour of every project and file, see [`SOLUTION-GUIDE.md`](SOLUTION-GUIDE.md).

| File | What to look for |
| --- | --- |
| `src/Demo2.Web/NorthstarShipping.cs` | The timeout, then a brand-new request with nothing tying it to the first. |
| `src/Demo2.CarrierApi/Program.cs` | `POST /labels`: creates a label every time; the commit-then-stall fault. |
| `src/Demo2.CarrierApi/LabelStore.cs` | The carrier's in-memory labels (numbering starts at L-901). |
| `src/Demo2.Web/LabelsPoller.cs` | How the page reads what the carrier really holds. |

## Try it yourself

- **Lengthen the timeout** (`TimeoutMs` above `StallMs`). The demo "works" now. Is the problem gone, or is the window only smaller? Any finite timeout can expire just before a response arrives.
- **Never retry.** If the carrier **didn't** receive the request, the customer's shipment never happens. Both choices are wrong without more information: that is the unknown-outcome state.
- **Give the retry an identity.** Send the same `Idempotency-Key` header on both attempts and have the carrier return the original label for a repeated key. [Demo 3](../Demo3-HardenedSystem/README.md) does exactly this.

## The takeaway

The first request didn't fail. **Our observation of it failed**, which is a very different problem. Retries need more than backoff: **retries need identity.**

Next: [Demo 3](../Demo3-HardenedSystem/README.md) gives the system that identity. [Demo 4](../Demo4-Recovery/README.md) repairs the two-label mess this demo leaves behind.

## Troubleshooting

| Symptom | Fix |
| --- | --- |
| **Carrier API** pill red | Carrier not running. Run `Start-Demo.ps1`, or `dotnet run --project src/Demo2.CarrierApi`. |
| Answered in milliseconds, no timeout | The stall didn't fire. Press **Reset order**, then **Send ship request** (not *Send clean*). |
| **Naive retry** greyed out | There is no timed-out attempt yet. Wait for the red meter. |
| Terminal empty but the diagram works | The carrier can't reach the web client's event feed. Is the web client on 7102? |
| Timeout fires too early or never | `TimeoutMs` must be smaller than `StallMs`. |
| Build fails on the first run | Install the .NET 10 SDK; run once with internet access to restore packages. |

Presenter material (stage script, rehearsal notes, rescue plans) is in [`FACILITATOR-GUIDE.md`](FACILITATOR-GUIDE.md) and [`DEMO-SCRIPT.md`](DEMO-SCRIPT.md).
