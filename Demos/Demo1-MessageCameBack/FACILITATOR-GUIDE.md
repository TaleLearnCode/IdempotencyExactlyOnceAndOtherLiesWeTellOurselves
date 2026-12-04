# Demo 1 — The Message Came Back — Facilitator guide

**Talk:** *Idempotency, Exactly-Once, and Other Lies We Tell Ourselves*
**Slot:** 12:00–16:30 into the talk (planned **4:30**, **hard stop 5:00**). Follows slide 11, "Let's break it." Leads into slide 12, "Nothing malfunctioned."
**The question:** *What happens when state commits but settlement doesn't?*
**The one image that must land:** a red **Reserved: 2** for an order that asked for **1**.

> **Which document is which:** [`DEMO-SCRIPT.md`](DEMO-SCRIPT.md) is the on-stage, step-by-step script with the exact words. **This guide** is everything around it: setup, checklists, rescue plans, timing, Q&A, and reference. [`README.md`](README.md) is for attendees reviewing the demo on their own.

> **Where things are:** presenting is in sections 1–6. Setup, troubleshooting, commands, and the Azure appendix are in sections 7–10. `DEMO-SCRIPT.previous.md` is the earlier version of this file; delete it when you're happy.

---

## 1. One-page cheat sheet (print this)

| | |
| --- | --- |
| **Start** | `Demos\Start-Emulators.ps1`, then `Demos\Start-AllDemos.ps1` (all four demos at once; a single demo: `Demos\Demo1-MessageCameBack\Start-Demo.ps1`). Then follow `DEMO-SCRIPT.md`. |
| **Open** | `http://localhost:7201` (browser full screen, F11) |
| **Keys** | `R` reset · `S` send + inject failure · `C` clean control run · `L` clear terminal |
| **Before you walk on** | Press `R`. Screen must read **Reserved 0 of 1 requested · No deliveries yet.** Status pills all green. |
| **Cue 1 (slide 11 ends)** | Switch to the browser. Say the **setup** lines. |
| **Cue 2** | Press `S`. Say the **execute** lines while the message travels. |
| **Cue 3** | Redelivery arrives on its own (about 2–4 s). **Say nothing** until `Reserved` turns red. Then the **redelivery** lines. |
| **Cue 4** | Switch back to slides (slide 12) for the **debrief**. |
| **Landing line** | "One logical order. Two business effects." |
| **Hard stop** | 5:00. If past **3:30** and not yet red, go to Rescue B. |
| **If it breaks** | Section 6. Worst case: show the pre-recorded run. |

---

## 2. What the audience should walk away with

1. The inventory write is **committed**. Service Bus has no way to know that.
2. The message came back: `deliveryCount` went from **1 → 2**, with a **different invocation ID**.
3. The naive handler repeated the same relative update: **`Reserved: 2`** for one logical order.
4. **Nothing malfunctioned.** Service Bus, Azure Functions, and Cosmos DB each did their job. *Our composition was wrong.*

Don't read logs aloud. The log is proof for the people who look; the story is carried by the animation and the counter.

**Refrain to land (slide 12 picks it up):** *What does the broker know? What does the application know?* The broker knew it delivered a message and never got a settlement. The database knew the reservation was committed. Nobody knew both.

---

## 3. Stage setup

### 3.1 Screen layout

| Screen | Content |
| --- | --- |
| **Projector/Main** | Slides, and the browser at `http://localhost:7201` as the only other full-screen app. Nothing else on this display. |
| **Laptop (presenter view)** | The run of show (section 5) or `DEMO-SCRIPT.md`, the Function host window, and a small prompt in `Demos\Demo1-MessageCameBack` for the console fallback. |

If you only have one screen, put the browser and slides on it, and keep this script on paper or on your phone.

### 3.2 Browser

- Chrome or Edge, **F11** full screen, profile with no extensions, bookmarks bar hidden.
- Zoom **125–150%** so the terminal text is readable from the back of the room. Check at the real projector resolution; the layout is built for 1080p and collapses to a single column below about 1100 px width.
- Theme: use the toggle (top right) to match the room. **Dark** for a dark room or a projector with weak contrast. **Light** for a bright room. The choice is remembered.
- Open the page in its **own window,** so Alt+Tab goes straight between slides and demo. Rehearse the switch.

### 3.3 Machine

- Windows **Do Not Disturb / Focus** on; notifications and Teams closed; power plan on high performance; laptop on mains.
- Docker Desktop running and the emulators healthy **before** you plug in (the first start pulls images and can take minutes).
- Display scaling: make a note of what you rehearsed at and don't change it on stage.

### 3.4 Take a safety net

Do this once, during rehearsal, then keep the files next to the deck:

- [ ] **Screen recording (30–60 s)** of one good full run, 1080p. Name it `demo1-good-run.mp4`.
- [ ] **Three screenshots:** (a) starting state, (b) after the first attempt (Reserved 1, red X on the Complete path), (c) final state (Reserved 2 red, debrief card).

Embedding the recording as a hidden backup slide is better than hunting for a file on stage.

---

## 4. Pre-flight checklist

### Night before / morning of
- [ ] `Start-Emulators.ps1` completes ("Emulators are up"). Service Bus, Cosmos DB, and Azurite are all running.
- [ ] `Start-Demo.ps1` builds cleanly (restore needs internet the first time; do it on good Wi-Fi, not at the venue).
- [ ] Full run, twice, back to back: `S` → red Reserved 2 → `R` → `S` again. Second run must behave like the first.
- [ ] Control run: `R`, then `C`. `Reserved` stays **1** and turns green, no red.
- [ ] Time one full run with a stopwatch while speaking the script. Target **4:30**. Note where you gain or lose time.
- [ ] Safety-net recording and screenshots captured (3.4).
- [ ] Power-cycle test: close everything, reboot, start from `Start-Emulators.ps1`. Know how long a cold start takes.

### 60 minutes before
- [ ] Docker Desktop running; emulators up (`Start-Emulators.ps1`).
- [ ] `Start-Demo.ps1` running with no errors. Function host window lists **NaiveReserve**.
- [ ] Browser opened at `http://localhost:7201`; four status pills green: **Service Bus · Cosmos DB · Function host · Live feed**.
- [ ] One full rehearsal run; then press `R`.

### 10 minutes before
- [ ] Do Not Disturb on. Browser full screen at the rehearsed zoom and theme.
- [ ] Press `R`. Confirm: **Reserved 0 of 1 requested**, attempts list says *No deliveries yet*, terminal shows the "new run" separator and the `Order NS-10482 reset` line.
- [ ] Press `L` to clear the terminal so the first line the audience sees is the real one.
- [ ] Alt+Tab rehearsal: slides → browser → slides.

### Final check (at the lectern, during slide 10)
- [ ] Pills green. Reserved 0. Terminal empty. **Don't touch anything else.**

---

## 5. Run of show

Times are from the speaker script. The spoken lines are the speaker script's wording; **bold** lines are the ones to land.

### 5.0 Slide 11, "Let's break it" (11:30–12:00)

> Rather than trust the diagram, let's make Riley reproduce the incident. We're going to let the inventory write commit... and then deliberately fail before successful message settlement.

**Action on the last sentence:** Alt+Tab to the browser. Don't click anything yet.

### 5.1 Setup — 12:00–12:30 (30 s)

**On screen:** the flow diagram idle (empty queue), **Reserved 0**, "of 1 requested", *No deliveries yet*, empty terminal. The cue line under the buttons reads *Order ready. Press Send message + inject failure.*

> Here's our synthetic Northstar order.
> One unit requested.
> Nothing reserved.
> First delivery.
> And I've enabled one prebuilt failure condition: **fail after the durable state change.**

**Gesture:** point at *Reserved 0 of 1*, then at the red *Send message + inject failure* button. Don't explain the architecture; slide 10 did that.

### 5.2 Execute — 12:30–14:00 (90 s)

**Action:** press **Send message + inject failure** (or `S`). The terminal gets a command line first, then the log lines.

Watch order, roughly one beat per item (the animation queue paces itself, about 0.5 s per move):

| Step | Terminal | Diagram | Counter |
| --- | --- | --- | --- |
| 1 | `$ send --fault PostCommitAbandon` then `SENT …` | Envelope travels Operator → Service Bus; one queue slot fills | 0 |
| 2 | `RECEIVED … deliveryCount=1 invocation=… messageId=…` | Envelope moves to the Function; badge **deliveryCount 1** | 0 |
| 3 | `COMMITTED … reserved=1` (amber) | Envelope moves to Cosmos DB, node pulses | **1** |
| 4 | `INJECTED PostCommitAbandon: abandoning the message after the commit …` (red, bold) | Function node turns red, **red X on the Complete() path** | 1 |

Timing: this is about 5–6 s end to end. **Fill it with the script, don't narrate the logs.**

> The Function receives the message.
> Inventory becomes one.
> Cosmos says the write committed.
> And now we inject the failure.

**Pause 2 seconds on the red X.**

> Notice what we **don't** have: **successful settlement.**

**Gesture:** point at the X on the `Complete()` path.

### 5.3 Observe redelivery — 14:00–15:15 (75 s)

Redelivery starts by itself within a couple of seconds, because the message was *abandoned* rather than left to time out. Don't press anything.

| Step | Terminal | Diagram | Counter |
| --- | --- | --- | --- |
| 5 | (queue slot refills, "redelivering…") | Envelope travels back from the Function to Service Bus along the red dashed path | 1 |
| 6 | `RECEIVED … deliveryCount=2 invocation=<different>` | Badge turns red: **deliveryCount 2** | 1 |
| 7 | `COMMITTED … reserved=2` (amber) | Envelope to Cosmos, node pulses | **2** (red) |
| 8 | `SETTLED … message completed` (green) | Green tick on `Complete()`; Function node briefly green | 2 |

Then the page settles: the Reserved card gets a red border and the line *One logical order. Two business effects.*, the attempts list shows two entries with different invocation IDs, and a **debrief card** appears (three green checks, then "Our composition was wrong.").

**Say nothing while the animation runs (about 4 s).** Let the counter turn red on its own. Then:

> Service Bus eventually gives us the message again.
> Different invocation.
> Delivery count has increased.
> But our naïve handler performs the same relative update again.
> And now:
> **Reserved quantity: two.**
> One logical order.
> **Two business effects.**

**Then stop talking for three seconds.** Point at the red **2**, then at the two rows in the attempts list (*deliveryCount 1* and *deliveryCount 2*, different invocation IDs).

### 5.4 Debrief — 15:15–16:30 (75 s)

**Action:** Alt+Tab back to the slides, advance to **slide 12, "Nothing malfunctioned"**. (Optionally leave the browser on the red state and read the debrief card first; it says the same thing.)

> Here's the important part.
> Service Bus didn't fail.
> Azure Functions didn't fail in some surprising undocumented way.
> Cosmos didn't fail.
> Every component did something reasonable within its own boundary.
> **Our composition was wrong.**

Then slide 12 carries on ("That's worth emphasizing...").

**Don't:** fix anything on screen, reset, or run the control case in the main flow. Demo 3 replays these same failures against the hardened design, so keep this one deliberately unfixed.

### 5.5 Optional: the control run (only if asked, or if you have 30 s spare)

Press `R`, then `C` (**Send clean**). One delivery, `Reserved 1`, green, no X, debrief card does not appear.

> Same code. Same message. No failure. It looks perfectly correct. The handler "works" until the world gets messy.

---

## 6. When things go wrong

### 6.1 Decision tree (during the demo)

| You see | Do |
| --- | --- |
| Nothing happens after `S` | Look at the pills. If **Service Bus** or **Function host** is red → Rescue C. Otherwise wait **5 s**, press `R` then `S` once more. |
| First attempt shows, no redelivery after **5 s** | Keep talking to the red X ("settlement never happened; the broker is waiting"). Redelivery after an abandon is fast, so something is stuck. At **3:30 elapsed** go to Rescue B. |
| Reserved goes to 2 **before** you press anything / starts at 1 | Leftover state. Press `R`, `S`. Say "let me start that clean." |
| Reserved goes to 1 and stays there, settles normally (green, no X) | The fault didn't fire (wrong button, or already fired). Press `R`, then `S` (not `C`). |
| Terminal is empty but the counter moves | The Function can't reach the web client (e.g. restarted). Keep going, the demo works without the terminal. Say "the counter is the proof." |
| Page frozen / "Live feed" pill red | Browser refresh (F5). The backlog and order state reload by themselves. |

### 6.2 Rescue levels

| Level | When | What | What you say |
| --- | --- | --- | --- |
| **A. Retry** | A hiccup in the first 30 s | `R`, then `S` | "Let me reset and run that again." |
| **B. Console fallback** | Web page misbehaving, host fine | In the small prompt: `dotnet run --project src/Demo1.Console -- send`, and `-- watch` in a second window | "The UI is a convenience; here's the raw version." The `watch` window shows **Reserved: 2** in red. |
| **C. Recording** | Emulator or Docker down; not fixable in 30 s | Play `demo1-good-run.mp4` (hidden backup slide) | "I'll show you a run I captured earlier." Same script, same lines. Keep it to about 60 s. |
| **D. Screenshots** | Everything down | Screenshots (b) then (c) | Narrate the sequence. The point is the final **Reserved: 2**. |

Never debug in front of the audience for more than about 20 seconds. The story is slide 12, not the tooling.

### 6.3 If you're running long

| Planned | Hard stop | Cut |
| --- | --- | --- |
| 4:30 | 5:00 | Drop the "Notice what we don't have" line to one short sentence. Skip the attempts list; point only at the red counter. Skip reading the debrief card (slide 12 says it). |

### 6.4 If you're running short

Open with the control run (`C`, 20 s) for contrast, `R`, then the main run. Only if you're **more than a minute under**.

---

## 7. Likely questions (short answers)

| Question | Answer |
| --- | --- |
| **"Isn't that just a bug in your handler?"** | It's a bug in the *assumption*. The handler is the one most teams ship: do the work, then complete. Every component honored its contract. That's the point of the demo, and Demo 3 shows the fix. |
| **"Doesn't Service Bus duplicate detection stop this?"** | Duplicate detection filters duplicate **sends** (same `MessageId` within a time window). It doesn't change what happens when a message is **delivered** but not settled. That's redelivery, by design. |
| **"Can't you complete first, then do the work?"** | Then you've moved the failure window: crash after complete and before the write loses the work. At-least-once vs at-most-once is a trade; neither gives you "exactly once" with side effects. |
| **"Why abandon? Real failures are crashes or timeouts."** | Abandon is the quick, repeatable stand-in. A crash, a lost lock, or a dropped connection after the commit looks identical to the broker: delivered, never settled. The timeout path just takes longer (lock duration). |
| **"What about Transactions/Sessions?"** | Service Bus transactions cover Service Bus operations, not your Cosmos write. Sessions give ordering and affinity, not exactly-once effects. Neither makes the Cosmos update safe to repeat. |
| **"Doesn't Cosmos have transactions / ETags?"** | Yes, and they're part of the fix (expected-version check), but alone they don't know *which logical operation* this was. Demo 3 combines identity, inbox, and version guard. |
| **"What stops it looping forever?"** | `MaxDeliveryCount` (10 here), then the message goes to the dead-letter queue. In the demo, the fault fires once, so the second delivery completes. |
| **"Is this realistic?"** | It's the most common production incident of this family: duplicated shipments, charges, emails. This demo just makes it reproducible. |
| **"Does this happen in Azure, or only the emulator?"** | Same broker semantics (Peek-Lock, abandon, `DeliveryCount`). The emulator is for reliability on stage; the appendix covers running it against real Azure. |

---

## 8. Technical reference

### 8.1 What's in the box

| Piece | Purpose |
| --- | --- |
| `src/Demo1.Functions` | Azure Functions (.NET 10 isolated), Service Bus Peek-Lock trigger, the **naive** handler. Host port **7101**. Posts its log lines to the web client (best effort). |
| `src/Demo1.Web` | Web client (ASP.NET Core, port **7201**): buttons, live terminal, animated flow, Reserved counter, attempts list, status pills. Light and dark. |
| `src/Demo1.Console` | Operator console (fallback): `reset`, `send`, `watch`, `show`. |
| `src/Demo1.Shared` | Message and document contracts; emulator-aware Cosmos client factory. |
| `emulator/servicebus-entities.json` | The Service Bus queue this demo needs. Merged into the shared emulator config. |
| `Start-Demo.ps1` | One-command start. |

| Resource | Name |
| --- | --- |
| Service Bus queue | `demo1-fulfillment-naive` (Peek-Lock, lock 1 min, max delivery count 10) |
| Cosmos DB database/container | `demo1` / `order-workflow` (partition key `/orderId`) |
| Ports | Functions host `7101`, web client `7201` |
| Order | `NS-10482`, Requested 1 |

**How the failure is injected:** the message carries an application property `demo.fault = PostCommitAbandon`. After committing to Cosmos DB, the handler **abandons** the message instead of completing it, which is what a lost lock, crash, or dropped connection looks like to the broker. A durable `faultsFired` entry on the order document makes the fault fire **once**, so the redelivery completes normally. No infrastructure is disrupted.

**Why the handler is naive on purpose:** it does `order.Reserved += quantity` with no operation identity, no inbox, and no version guard. It's the "idempotent handler" box somebody ticked in the architecture review.

**Where the page's data comes from:** the terminal shows the Function's real log lines (posted to `/api/events`). The counter and attempts list are read from the Cosmos DB document every 400 ms, so they show what is actually stored, not what the Function claims.

### 8.2 Starting the demo

```powershell
# from the Demos folder
.\Start-Emulators.ps1
.\Demo1-MessageCameBack\Start-Demo.ps1
```

Or `.\Demo1-MessageCameBack\Start-Demo.ps1 -StartEmulators`; or `.\Start-AllDemos.ps1` for every demo.

`Start-Demo.ps1` builds, resets the order (creating the Cosmos database and container on first run), starts the Function host (7101) and web client (7201) in their own windows, and opens the browser. Switches: `-Console` also opens the classic `watch` window, `-NoWeb` skips the web client, `-NoBrowser` doesn't open the browser, `-NoBuild` skips the build.

Emulator install and start-up details: [`../EMULATORS.md`](../EMULATORS.md). Package versions: Functions Worker 2.52.0, Service Bus extension 5.24.0, `Azure.Functions.Sdk/1.0.0`; `Microsoft.Azure.Cosmos` floats on `3.*`, so pin it once you're happy with a build.

### 8.3 Web client controls

| Control | Key | Action |
| --- | --- | --- |
| Reset order | `R` | Overwrites the order: Requested 1, Reserved 0, no attempts. Starts a new run in the terminal. |
| Send message + inject failure | `S` | Sends the command with `demo.fault = PostCommitAbandon` |
| Send clean | `C` | Control run, no fault |
| Clear terminal | `L` | Clears the log pane (state is untouched) |
| Theme | | Cycles system → light → dark |

Status pills: **Service Bus**, **Cosmos DB**, **Function host** are TCP reachability checks every 3 s; **Live feed** is the browser's event stream to the web client.

### 8.4 Configuration

Committed settings already point to the local emulators:

- Functions: `src/Demo1.Functions/local.settings.json` (includes `DemoEventSink` = `http://localhost:7201/api/events`; clear it to turn the live feed off)
- Web client: `src/Demo1.Web/appsettings.json` (override with `appsettings.local.json`, git-ignored, or `DEMO1_…` environment variables)
- Console: `src/Demo1.Console/appsettings.json` (same override options)

The emulator connection strings use well-known public development credentials, so nothing secret is committed.

### 8.5 Console commands

```powershell
# from the Demos\Demo1-MessageCameBack folder
dotnet run --project src/Demo1.Console -- reset [orderId]
dotnet run --project src/Demo1.Console -- send  [orderId] [--fault none|PostCommitAbandon]
dotnet run --project src/Demo1.Console -- watch [orderId]
dotnet run --project src/Demo1.Console -- show  [orderId]
```

The web client follows these too, since both read the same order.

---

## 9. Troubleshooting

| Symptom | Likely cause | Quick fix |
| --- | --- | --- |
| `Start-Demo.ps1` says an emulator is "not running" | Emulators not started | `..\Start-Emulators.ps1` (see `..\EMULATORS.md`) |
| Page says "No order yet" | No reset yet | Press `R` |
| Service Bus pill red | Emulator down or not started | `..\Start-Emulators.ps1`; check Docker |
| Cosmos pill red | Emulator not running or wrong port | Start it; check `Cosmos:ConnectionString` |
| Function host pill red | Host not running on 7101 | Start it from `Start-Demo.ps1` or `dotnet run --project src/Demo1.Functions` |
| Send fails with "entity not found" | Queue not in the emulator's `Config.json` | `..\Start-Emulators.ps1 -RestartServiceBus` (see "Adding queues" in `..\EMULATORS.md`) |
| Send works, but nothing happens | Host not running or wrong queue | Host window up? `DemoQueue` = `demo1-fulfillment-naive` |
| Host fails at start with a storage error | Azurite not running | `Start-Demo.ps1` starts it; or `..\scripts\Start-Azurite.ps1` |
| Terminal empty, counter moves | Function can't reach the web client | Is the web client running on 7201? Is `DemoEventSink` set? Demo still works without it |
| Reserved stays at 1, no redelivery | Fault did not fire | Press `R`, then `S` (not `C`) |
| Reserved already 2 on the first send | Leftover state | Press `R` before each run |
| Redelivery takes a long time | Lock-expiry path rather than abandon | Wait out the lock (1 min) or use Rescue C |
| Cosmos connection or certificate errors | Scheme mismatch (Windows emulator `https://`, Linux container `http://`) | Fix the scheme in all connection strings (`..\EMULATORS.md`, section 5) |
| Port 7201 or 7101 already in use | Previous run still going | Close the old windows, or run `Start-Demo.ps1 -NoWeb` and reuse the one that's running |

**Reset between runs:** press `R`. It overwrites the same order document; no queue purge and no infrastructure change is needed.

---

## 10. Where this leads, and the Azure appendix

The same order, failure, and naive handler are the "before" picture. **Demo 3** replays these exact failures against the hardened design (stable `OperationId`, inbox, expected version, outbox). Demo 1 stays unfixed, so the failure is undeniable.

### Appendix — running against real Azure instead of the emulators

1. Create the resources (replace the placeholders):

   ```bash
   az group create --name <rg> --location <region>
   az servicebus namespace create --name <sb-namespace> --resource-group <rg> --sku Standard
   az servicebus queue create --name demo1-fulfillment-naive \
     --namespace-name <sb-namespace> --resource-group <rg> --max-delivery-count 10 --lock-duration PT1M
   az cosmosdb create --name <cosmos-account> --resource-group <rg>
   ```

   The reset action creates the Cosmos database and container itself.
2. Copy `src/Demo1.Functions/local.settings.azure.sample.json` over `local.settings.json`, and `src/Demo1.Console/appsettings.azure.sample.json` over `appsettings.json` (or into `appsettings.local.json`). Put the same two connection strings in `src/Demo1.Web/appsettings.local.json`.
3. Skip the emulators. You still need Azurite (or a storage account) for `AzureWebJobsStorage`. `Start-Demo.ps1` checks the local emulator ports, so start the pieces by hand instead: `dotnet run --project src/Demo1.Functions`, `dotnet run --project src/Demo1.Web`, then use the page. The status pills are plain TCP reachability checks (the Function host one probes localhost), so treat them as a hint only when running against remote services.
