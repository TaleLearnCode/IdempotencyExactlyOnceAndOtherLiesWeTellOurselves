# Demo 3 — The Hardened System — Facilitator guide

**Talk:** *Idempotency, Exactly-Once, and Other Lies We Tell Ourselves*
**Slot:** 36:15–43:30 into the talk (planned **7:15**, **hard stop 8:00**). Follows slide 26, "Break it again." Leads into slide 27, "Duplicates still happened."
**The question:** *Give the new architecture the same failures. What happens to the business state?*
**The one image that must land:** the scoreboard: **Reserved 1 · Labels 1 · Order version 4 · Duplicates absorbed 2 · Corruption 0.**

> **Which document is which:** [`DEMO-SCRIPT.md`](DEMO-SCRIPT.md) is the on-stage, step-by-step script with the exact words. **This guide** is everything around it: setup, checklists, rescue plans, timing, Q&A, and reference. [`README.md`](README.md) is for attendees reviewing the demo on their own.

This demo is **self-contained**: its own solution, queue (`demo3-ship-commands`), Cosmos DB database (`demo3`), and ports. It shares only the local emulators with Demo 1 (see [`../EMULATORS.md`](../EMULATORS.md)).

---

## 1. One-page cheat sheet (print this)

| | |
| --- | --- |
| **Start** | `Demos\Start-Emulators.ps1`, then `Demos\Start-AllDemos.ps1` (all four demos at once; a single demo: `Demos\Demo3-HardenedSystem\Start-Demo.ps1`). Then follow `DEMO-SCRIPT.md`. |
| **Open** | `http://localhost:7303` (browser full screen, F11) |
| **Keys** | `R` reset · `A` redeliver it · `B` send it twice · `C` send old state · `D` replay carrier call · `L` clear terminal |
| **Before you walk on** | Press `R`. Scoreboard shows **Reserved 0 · Labels 0 · Order version 3**. All five status pills green. |
| **Cue 1 (slide 26 ends)** | Switch to the browser. Press `A`. |
| **Cue 2** | Experiment A plays itself (about 8 s). Say the **redelivery** lines. Land "**Duplicate.**" |
| **Cue 3** | Press `B`. Land "**The inbox wins.**" |
| **Cue 4** | Press `C`. Land "**state-machine correctness.**" (First thing to cut.) |
| **Cue 5** | Press `D`. Land "**Same intention. Same effect.**" |
| **Cue 6** | Point at the scoreboard. Land "**duplicate business state: zero.**" |
| **Hard stop** | 8:00. If past **5:30** after B, skip C and go straight to D or the debrief. |
| **If it breaks** | Section 6. Worst case: show the pre-recorded run. |

---

## 2. What the audience should walk away with

1. **Redelivery** (Demo 1's exact failure) is now a **DUPLICATE**: the inbox already holds that operation, so there is no second business mutation.
2. **Transport identity is not business identity.** A different `MessageId` with the same `OperationId` is still the same intention. The inbox wins; broker duplicate detection and application idempotency are complementary.
3. **Old work is as dangerous as duplicate work.** A command that believes the order is at version 2 is rejected when it is at version 4. That is state-machine correctness, not duplicate detection.
4. **The carrier honors the same identity.** Replaying the call with the same `Idempotency-Key` returns the original label.
5. **Duplicates still happened. Corruption didn't.** We did not defeat distributed systems; we made retries, redelivery, and replays safe.

The design in one breath: the Function makes **one atomic decision** in a single Cosmos DB partition (order, inbox, outbox, and audit committed together). Service Bus and the carrier are **outside** that transaction, which is why the outbox exists and why the carrier needs the same operation identity. *We're not eliminating uncertainty. We're containing it.*

---

## 3. Stage setup

### 3.1 Screen layout

| Screen | Content |
| --- | --- |
| **Projector / Main** | Slides, and the browser at `http://localhost:7303` as the only other full-screen app. |
| **Laptop (presenter view)** | The run of show (section 5) or `DEMO-SCRIPT.md`, and the Function host window if you want to glance at the raw log. |

### 3.2 Browser

- Chrome or Edge, **F11**, no extensions, bookmarks bar hidden. Zoom **125–150%**; check at the real projector resolution. This page has the most on it of any demo (flow, scoreboard, record lists, terminal), so rehearse it at the zoom you'll actually use. Layout is built for 1080p and collapses to one column below about 1100 px.
- Theme: toggle (top right). **Dark** for a dark room, **Light** for a bright one. The choice is remembered.
- Open the page in its **own window**, so Alt+Tab goes straight between slides and demo. Rehearse the switch.

### 3.3 Machine

- Windows **Do Not Disturb / Focus** on; notifications and Teams closed; mains power, high-performance plan.
- Docker Desktop running and the emulators healthy before you plug in. Ports **7103**, **7203**, **7303** free.

### 3.4 Take a safety net

During rehearsal, once:

- [ ] **Screen recording (about 2 min)** of one complete A → B → C → D run, 1080p: `demo3-good-run.mp4`, ideally as a hidden backup slide.
- [ ] **Three screenshots:** (a) starting state, (b) after A (accepted banner, then DUPLICATE banner, inbox 1, outbox published), (c) final state (scoreboard, debrief card).

---

## 4. Pre-flight checklist

### One-off setup
- [ ] The Service Bus emulator knows the queue `demo3-ship-commands`. `Demos\emulators\servicebus\Config.json` already lists it; if the emulator was started earlier, restart it: `..\Start-Emulators.ps1 -RestartServiceBus`. If you use your own emulator install, re-run `..\scripts\Install-ServiceBusConfig.ps1` (see `..\EMULATORS.md`, "Adding queues").

### Night before / morning of
- [ ] `Start-Demo.ps1` builds cleanly (restore needs internet the first time).
- [ ] Full run twice back-to-back: `R`, `A`, `B`, `C`, `D`, then `R` again. The second run must match the first.
- [ ] Check the numbers after each full run: **Reserved 1 · Labels 1 · Version 4 · Duplicates 2 · Stale 1 · Corruption 0**, debrief card visible.
- [ ] Time one run while speaking the script. Target **7:15**. Note where you gain or lose time.
- [ ] Safety-net recording and screenshots captured (3.4).
- [ ] Reboot test: start from cold. Know how long it takes (emulators, then `Start-Demo.ps1`).

### 60 minutes before
- [ ] Docker running; emulators up. `Start-Demo.ps1` running; three windows open (**Mock carrier**, **Function host**, **Web client**) with no errors. The Function host lists **ShipOrder**.
- [ ] Browser at `http://localhost:7303`; pills green: **Service Bus · Cosmos DB · Function host · Carrier API · Live feed**.
- [ ] One full rehearsal run; then press `R`.

### 10 minutes before
- [ ] Do Not Disturb on. Browser full screen at the rehearsed zoom and theme.
- [ ] Press `R`. Confirm **Order version 3**, **Reserved 0**, **Labels 0**, inbox and outbox empty, carrier *no labels*.
- [ ] Press `L` to clear the terminal.
- [ ] Alt+Tab rehearsal: slides → browser → slides.

### Final check (at the lectern, during slide 25)
- [ ] Pills green. Reserved 0, version 3. Terminal empty. **Don't touch anything else.**

---

## 5. Run of show

Times from the speaker script. The spoken lines are the speaker script's wording; **bold** lines are the ones to land. Pacing is not wall-clock-exact: the animation queue runs about half a second per step, so talk to the screen, not over it.

### 5.0 Slide 26, "Break it again" (35:45–36:15)

> So let's be unfair to the new architecture. We're going to give it the same failures. Then we're going to send the same logical operation twice. Then we're going to send it stale work. The goal isn't to make duplicates disappear. Watch what happens to the **business state**.

**Action on the last sentence:** Alt+Tab to the browser. Don't click yet.

**On screen:** Operator → Service Bus → Function → **Cosmos DB partition** (a dashed box holding four chips: Order, Inbox, Audit, Outbox) → Carrier. The scoreboard under *Business state* reads **Reserved 0 · Labels 0 · Order version 3**. The cue under the buttons reads *Order ready at version 3. Press A.*

### 5.1 Experiment A: Redelivery — 36:15–38:00 (105 s)

**Action:** press **A, Redeliver it** (or `A`).

| Step | Terminal | Flow | Scoreboard |
| --- | --- | --- | --- |
| 1 | `$ send --experiment A …`, `SENT ShipOrder op=Ship:NS-10482:v3 expectedVersion=3 … fault=PostCommitAbandon` | Envelope Operator → Service Bus; the top line shows `operationId Ship:NS-10482:v3 · expectedVersion 3 · messageId …` | – |
| 2 | `RECEIVED … deliveryCount=1 …` | Envelope → Function; badge **deliveryCount 1** | – |
| 3 | `ACCEPTED … inbox=ACCEPTED order v3 -> v4 outbox=CREATED reserved=1 (one atomic commit)` (amber) | Envelope → the partition box; box pulses **green**; chips **Order, Inbox, Outbox, Audit** light up one after another; banner **ACCEPTED · order v3 → v4 · one atomic commit** | **Reserved 1 · Version 4** |
| 4 | `INJECTED PostCommitAbandon: abandoning the message after the commit …` (red) | Function turns red with a **✕**; envelope loops back to Service Bus (*redelivering…*) | – |
| 5 | `RECEIVED … deliveryCount=2 invocation=<new> …` | Badge turns red: **deliveryCount 2** | – |
| 6 | `DUPLICATE … already in the inbox. No business mutation.` | Envelope → partition; box **blue**; **Inbox** chip highlights, **Order** chip stays still; banner **DUPLICATE · already in the inbox · no business mutation** | **Duplicates 1**, Reserved still **1** |
| 7 | `SETTLED … message completed` (green) | Function flashes green | – |

Somewhere in steps 3–7 the **outbox relay** runs (timing varies by up to half a second): `RELAY publishing outbox … with Idempotency-Key=…`, the carrier's `RECEIVED` / `CREATED label L-901`, and `RELAY outbox … marked Published: label L-901`. On screen, an envelope travels from the Outbox chip to the Carrier; the Outbox chip changes to **→ L-901**, and the scoreboard shows **Labels 1**. You don't need to narrate it yet; it pays off in experiment D.

> First attempt.
> Operation ID is accepted.
> Inbox record created.
> Order moves from version three to version four.
> Outbox record created.
> Atomic commit.

*(Gesture: point at the four chips lighting up together inside the dashed box.)*

> Now we deliberately create the same settlement problem.
> Service Bus redelivers.
> New invocation.
> Same operation ID.
> And this time:
> **Duplicate.**
> No second business mutation.

**Pause on the blue DUPLICATE banner for two seconds.** Point at **Reserved 1** and **Order version 4**: the same numbers as before the redelivery. Demo 1 ended on a red 2 here.

### 5.2 Experiment B: Different MessageId, same OperationId — 38:00–40:00 (120 s)

**Action:** press **B, Send it twice** (or `B`).

| Step | Terminal | Flow | Scoreboard |
| --- | --- | --- | --- |
| 1 | `SENT … op=Ship:NS-10482:v3 … messageId=<different>` | Top line shows the new `messageId`, same `operationId` | – |
| 2 | `RECEIVED … deliveryCount=1 …` (a first delivery of a *different* message) | Badge **deliveryCount 1**, new message ID | – |
| 3 | `DUPLICATE … already in the inbox …` | Blue box, Inbox chip, banner **DUPLICATE** | **Duplicates 2**; Reserved **1**, Labels **1**, Version **4** unchanged |
| 4 | `SETTLED …` | Function flashes green | – |

> Now let's make it harder.
> This isn't even the same transport message.
> Different Message ID.
> Same logical operation.
> Broker-level identity says these are different.
> Business-level identity says they're the same.
> **The inbox wins.**
> Still one reservation.
> Still one downstream intention.

**Gesture:** point at the top line: two different message IDs have been seen with the one `operationId`. Then at **Labels 1**.

### 5.3 Experiment C: Stale command — 40:00–41:30 (90 s) *(first thing to cut)*

**Action:** press **C, Send old state** (or `C`).

| Step | Terminal | Flow | Scoreboard |
| --- | --- | --- | --- |
| 1 | `SENT … op=Ship:NS-10482:v2 expectedVersion=2 …` | New operation ID, `expectedVersion 2` | – |
| 2 | `RECEIVED …` | Badge deliveryCount 1 | – |
| 3 | `REJECTED_STALE … expectedVersion=2 actualVersion=4. Stale transition refused.` (amber) | Box **amber**; **Order** and **Inbox** chips amber; banner **REJECTED_STALE · expected v2, order is v4** | **Stale rejected 1**; everything else unchanged |
| 4 | `SETTLED …` | Function flashes green | – |

> Now here's an old command.
> It believes the order is version two.
> The order is actually version four.
> We don't blindly apply it.
> We reject the stale transition.
> That's not duplicate detection.
> **That's state-machine correctness.**

### 5.4 Carrier — 41:30–42:30 (60 s)

**Action:** press **D, Replay carrier call** (or `D`). This sends the carrier the very same call a relay retry would: same `Idempotency-Key` (`Ship:NS-10482:v3`).

| Step | Terminal | Flow | Scoreboard |
| --- | --- | --- | --- |
| 1 | `$ replay-carrier --key Ship:NS-10482:v3` | – | – |
| 2 | Carrier: `RECEIVED POST /labels … Idempotency-Key=Ship:NS-10482:v3`, then `REPLAYED same Idempotency-Key …: returning the ORIGINAL label L-901. No second label.` (green) | Carrier lights up; banner **CARRIER · same key → original L-901 · no second label** | **Labels** stay **1** |
| 3 | `REPLAY carrier answered 200: label L-901, replayed=true` | – | – |

> And when the carrier sees the same operation again, it doesn't create another label.
> It returns the result associated with the original idempotency key.
> **Same intention.**
> **Same effect.**

### 5.5 Debrief — 42:30–43:30 (60 s)

The **debrief card** appears (three green checks and *Corruption didn't happen.*). The *Corruption* tile is green with **0**.

**Point at the scoreboard** and read it, slowly:

> Look at the dashboard.
> We absolutely had duplicates.
> We had retries.
> We had redelivery.
> We had stale work.
> What we don't have...
> **is duplicate business state.**

Then advance to **slide 27, "Duplicates still happened."** *(Reserved 1 · Labels 1 · Order version 4 · Duplicates 2 · Corruption 0.)*

**Don't:** reset, change anything, or explain the code. Slides 22–25 already carried the design.

---

## 6. When things go wrong

### 6.1 Decision tree

| You see | Do |
| --- | --- |
| Nothing happens after `A` | Look at the pills. **Service Bus** or **Function host** red → Rescue C. All green → wait 5 s, then `R` and `A` again. |
| `A` is accepted, but there is **no redelivery** after about 5 s | Keep talking over the red ✕ ("settlement never happened; the broker is waiting"). At 5:30 elapsed, go to Rescue C or D. |
| `A` shows **DUPLICATE** straight away (no ACCEPTED) | The operation was already in the inbox from an earlier run. Press `R`, then `A`. Say "let me start that clean." |
| Labels stay **0** after A | The relay hasn't reached the carrier. Check the **Carrier API** pill; if green, wait a second (the relay polls every 0.5 s). If red: restart the carrier window (Rescue B). |
| `B` shows **ACCEPTED** | A earlier run's state was reset (or A didn't happen). Press `R`, then `A`, `B`. |
| `D` says "No outbox record yet" | Experiment A hasn't run since the last reset. Run `A` first, or skip D and go to the debrief. |
| Debrief card never appears | It needs all of A, B, C, **and** D (Duplicates ≥ 2, Stale ≥ 1, carrier replay seen). If you cut C or D, read the scoreboard aloud instead. |
| Terminal empty, but the scoreboard moves | The Function/relay/carrier can't reach the web client's event feed. Keep going; the scoreboard is the proof. |
| Page frozen / **Live feed** pill red | F5. Backlog and state reload by themselves. |

### 6.2 Rescue levels

| Level | When | What | What you say |
| --- | --- | --- | --- |
| **A. Retry** | A hiccup in the first 30 s | `R`, then `A` | "Let me reset and run that again." |
| **B. Restart one piece** | One window crashed | Close it, rerun `Start-Demo.ps1 -NoBuild` (it only starts what isn't already listening) | "One moment while I restart a component." (Keep it under 30 s.) |
| **C. Recording** | Emulators or host won't recover in 30 s | Play `demo3-good-run.mp4` | "I'll show you a run I captured earlier." Same script, same lines. |
| **D. Screenshots** | Everything down | Screenshots (b) then (c) | Narrate it. The point is the final scoreboard. |

Never debug in front of the audience for more than about 20 seconds.

### 6.3 If you're running long (speaker-script guardrail)

| Planned | Hard stop | Cut |
| --- | --- | --- |
| 7:15 | 8:00 | **Drop experiment C** (stale command); the concept is on slide 25. Keep A and B. If you need more, shorten D to "the carrier does the same thing" and read the scoreboard. The debrief card won't appear without C and D; read the numbers aloud. |

---

## 7. Likely questions (short answers)

| Question | Answer |
| --- | --- |
| **"Is this exactly-once?"** | No. It is at-least-once delivery with an idempotent effect: *effectively once*, and only inside the boundaries we control. The title is the point. |
| **"Doesn't Service Bus duplicate detection do this?"** | It filters duplicate **sends** with the same `MessageId` inside a time window. Experiment B uses a different `MessageId`, so it wouldn't help; and it does nothing about redelivery of an unsettled message. Complementary, not interchangeable. |
| **"Why an inbox *and* an expected version?"** | They answer different questions. The inbox says *have I decided this operation?* (duplicates). The version says *is the state what this command expects?* (stale work). Both are checked, and both are committed atomically. |
| **"What if two workers race?"** | Checking first isn't enough. The atomic batch is the guard: the inbox id is derived from the operation ID, so only one batch can create it, and the order is guarded by its ETag. The loser gets a conflict, re-reads, and lands on DUPLICATE or STALE. |
| **"Why Cosmos DB? Couldn't SQL do this?"** | Yes. Cosmos is used because the transaction boundary is explicit: everything for one order shares a logical partition, so one transactional batch covers the order, inbox, outbox, and audit. A relational transaction would do the same job. |
| **"What if the relay crashes after calling the carrier?"** | The outbox record stays `Pending`, the relay retries, and the carrier sees the same `Idempotency-Key` and returns the original label. Experiment D is exactly that retry. |
| **"Does the inbox grow forever?"** | Give inbox records a TTL longer than your longest realistic redelivery/replay window (and the carrier's key-retention window). The demo doesn't set one. |
| **"Is the carrier call exactly-once then?"** | It's idempotent: repeated calls with the same key have one effect. That's the downstream layer in the defense-in-depth stack. |
| **"Does this fix Demo 2?"** | Yes: the retry carries the same operation identity, so the carrier can recognize it. Demo 4 repairs the damage Demos 1 and 2 left behind. |

---

## 8. Technical reference

### 8.1 What's in the box

| Piece | Purpose |
| --- | --- |
| `src/Demo3.Functions` | Azure Functions (.NET 10 isolated) on port **7103**. `ShipOrder` (Service Bus Peek-Lock trigger) calls `OrderDecider` for the atomic decision. `OutboxRelay` (a background service in the same host) publishes Pending outbox records to the carrier. Both post their log lines to the web client (best effort). |
| `src/Demo3.CarrierApi` | Mock carrier (ASP.NET Core minimal API, port **7203**). `POST /labels` creates a label, or returns the original for a repeated `Idempotency-Key` (200 + `Idempotent-Replayed: true`). `GET /labels`, `POST /admin/reset`. |
| `src/Demo3.Web` | The UI and operator (ASP.NET Core, port **7303**): experiment buttons, animated flow with the transaction boundary, scoreboard, inbox/outbox lists, live terminal. Light and dark. |
| `src/Demo3.Shared` | Contracts, Cosmos documents, event type, and the emulator-aware Cosmos client factory. |
| `emulator/servicebus-entities.json` | The Service Bus queue this demo needs (`demo3-ship-commands`). Merged into the shared emulator config. |
| `Start-Demo.ps1` | One-command start. |

| Resource | Name |
| --- | --- |
| Service Bus queue | `demo3-ship-commands` (Peek-Lock, lock 1 min, max delivery count 10, broker duplicate detection **off**) |
| Cosmos DB database/container | `demo3` / `order-workflow` (partition key `/orderId`) |
| Order | `NS-10482`, Requested 1, **version 3** at reset |
| Operation IDs | `Ship:NS-10482:v3` (real), `Ship:NS-10482:v2` (stale) |
| Ports | Functions `7103`, carrier `7203`, web client `7303` |

### 8.2 How the hardened handler decides

For each command, `OrderDecider` does this (see `src/Demo3.Functions/OrderDecider.cs`):

1. **Inbox check.** Is there already an inbox record `inbox:{operationId}`? Then it is a **DUPLICATE**: write an audit entry, change nothing else.
2. **Version check.** Does `ExpectedVersion` equal the order's current `Version`? If not, **REJECTED_STALE**: commit only an inbox record (outcome `REJECTED_STALE`) and an audit entry.
3. **Atomic commit (ACCEPTED).** One Cosmos DB **transactional batch** in the order's partition: replace the order (version + 1, reservation applied, guarded by its **ETag**), create the **inbox** record, create the **outbox** record, create the **audit** entry.
4. If the batch fails with a conflict or a failed ETag precondition, someone else decided first: re-read and re-evaluate (up to five times).

Steps 1 and 2 are a fast path. The batch is the real guard.

**The failure injection (experiment A)** is Demo 1's: the message carries `demo.fault = PostCommitAbandon`. When the decision is **ACCEPTED** and that property is present, the handler **abandons** the message after the commit. The redelivery is a DUPLICATE, so it is never abandoned again and completes normally.

**The relay** polls Cosmos DB every 500 ms for Pending outbox records, calls `POST /labels` on the carrier with `Idempotency-Key = operationId`, then marks the record Published (ETag-guarded). A production relay might use the change feed instead of polling.

**The scoreboard** is read from Cosmos DB and the carrier every 500 ms, not from component logs. *Corruption* is business effects beyond the number of accepted operations: `max(0, reserved − accepted) + max(0, labels − accepted)`.

### 8.3 Starting the demo

```powershell
# from the Demos folder
.\Start-Emulators.ps1
.\Demo3-HardenedSystem\Start-Demo.ps1
```

Or `.\Demo3-HardenedSystem\Start-Demo.ps1 -StartEmulators`; or `.\Start-AllDemos.ps1` for every demo. The script builds, checks the emulator ports, starts Azurite if needed, then opens three windows (carrier, Function host, web client) and the browser. Switches: `-StartEmulators`, `-NoBrowser`, `-NoBuild`.

Requires Docker, the .NET 10 SDK, Azure Functions Core Tools v4, and PowerShell. Emulator install and start-up details: [`../EMULATORS.md`](../EMULATORS.md). Package versions: Functions Worker 2.52.0, Service Bus extension 5.24.0, `Azure.Functions.Sdk/1.0.0`; `Microsoft.Azure.Cosmos` floats on `3.*`, so pin it once you're happy with a build.

### 8.4 Web client controls

| Control | Key | Action |
| --- | --- | --- |
| Reset order | `R` | Clears the order's inbox, outbox, and audit, seeds the order at **version 3** (requested 1, reserved 0), and resets the carrier |
| A · Redeliver it | `A` | `Ship:NS-10482:v3`, expectedVersion 3, with the post-commit abandon fault |
| B · Send it twice | `B` | Same `OperationId`, brand-new `MessageId`, no fault |
| C · Send old state | `C` | `Ship:NS-10482:v2`, expectedVersion 2 |
| D · Replay carrier call | `D` | Same carrier call again with the same `Idempotency-Key` |
| Clear terminal | `L` | Clears the log pane (state is untouched) |
| Theme | | Cycles system → light → dark |

The pills are TCP reachability checks every 3 s (**Service Bus**, **Cosmos DB**, **Function host**, **Carrier API**); **Live feed** is the browser's event stream to the web client.

### 8.5 Configuration

Committed settings already point at the local emulators:

- Functions: `src/Demo3.Functions/local.settings.json` (includes `CarrierBaseUrl` and `DemoEventSink`; clear `DemoEventSink` to turn the live feed off)
- Web client: `src/Demo3.Web/appsettings.json` (override with `appsettings.local.json`, git-ignored, or `DEMO3_…` environment variables)
- Carrier: `src/Demo3.CarrierApi/appsettings.json`

The emulator connection strings use well-known public development credentials, so nothing secret is committed.

---

## 9. Troubleshooting

| Symptom | Likely cause | Quick fix |
| --- | --- | --- |
| `Start-Demo.ps1` says an emulator is "not running" | Emulators not started | `..\Start-Emulators.ps1` (see `..\EMULATORS.md`) |
| Experiments fail with "entity not found" | The emulator doesn't know `demo3-ship-commands` | `..\Start-Emulators.ps1 -RestartServiceBus` (the generated `Config.json` already lists it) |
| Service Bus / Cosmos / Function host / Carrier pill red | That component isn't running | Check its window; see the matching rows above |
| Page shows "No order yet" | No reset yet | Press `R` |
| Host fails at start with a storage error | Azurite not running | `Start-Demo.ps1` starts it; or `..\scripts\Start-Azurite.ps1` |
| `ACCEPTED` never appears | Function host not running, or wrong queue | Host window up and listing `ShipOrder`? `DemoQueue` = `demo3-ship-commands` |
| First experiment shows `DUPLICATE` | State from an earlier run | Press `R` |
| Labels stay 0 | Relay can't reach the carrier | Carrier window up? `CarrierBaseUrl` in `local.settings.json` |
| Atomic commit errors in the Function log | Cosmos emulator problem, or the order doesn't exist | Press `R` (it creates the database, container, and order) |
| Cosmos connection or certificate errors | Scheme mismatch (Windows emulator `https://`, Linux container `http://`) | Fix the scheme in all connection strings (`..\EMULATORS.md`, section 5) |
| Port 7103, 7203, or 7303 in use | Previous run still going | Close the old windows |
| Leftover messages from an old run are processed | Queue still holds earlier messages | Reset, then restart the Service Bus emulator (`..\Stop-Emulators.ps1` discards all emulator data) |

---

## 10. Where this leads

This demo leaves the order **clean**: one reservation, one label, version 4, no corruption. **Demo 4** goes the other way: the "two units reserved, two labels" mess left by Demos 1 and 2 is found by reconciliation and repaired, with its own stable repair identity and expected order version.
