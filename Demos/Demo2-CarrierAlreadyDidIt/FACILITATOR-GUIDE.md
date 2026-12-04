# Demo 2 — The Carrier Already Did It — Facilitator guide

**Talk:** *Idempotency, Exactly-Once, and Other Lies We Tell Ourselves*
**Slot:** 22:00–25:30 into the talk (planned **3:30**, **hard stop 4:00**). Follows slide 17, "Let's make the outcome unknowable." Leads into slide 18, "The second lie."
**The question:** *What does a timeout mean, and what does a naive retry do?*
**The one image that must land:** two labels, **L-901** and **L-902**, for one order.

> **Which document is which:** [`DEMO-SCRIPT.md`](DEMO-SCRIPT.md) is the on-stage, step-by-step script with the exact words. **This guide** is everything around it: setup, checklists, rescue plans, timing, Q&A, and reference. [`README.md`](README.md) is for attendees reviewing the demo on their own.

This demo is **self-contained** and needs **no emulators**: no Docker, no Service Bus, no Cosmos DB, no Azurite. It is two .NET processes (a mock carrier API and Northstar's web client), so it is also the easiest demo to bring back if something else on the machine is misbehaving.

---

## 1. One-page cheat sheet (print this)

| | |
| --- | --- |
| **Start** | `Demos\Start-Emulators.ps1`, then `Demos\Start-AllDemos.ps1` (all four demos at once; a single demo: `Demos\Demo2-CarrierAlreadyDidIt\Start-Demo.ps1`). Then follow `DEMO-SCRIPT.md`. |
| **Open** | `http://localhost:7102` (browser full screen, F11) |
| **Keys** | `R` reset · `S` send ship request (carrier commits, then stalls) · `T` naive retry · `C` clean control run · `L` clear terminal |
| **Before you walk on** | Press `R`. Screen must read **0 labels at the carrier · No requests yet.** Both status pills green. |
| **Cue 1 (slide 17 ends)** | Switch to the browser. Say "Northstar sends the request" and press `S`. |
| **Cue 2** | Let the wait meter fill (5 s) while you say the **execute** lines. Land "And... timeout." when it turns red. |
| **Cue 3** | Say the retry lines, then press `T`. **Say nothing** until the second chip turns red. |
| **Cue 4** | Debrief at the screen or back on slide 18. |
| **Landing line** | "Retries need identity." |
| **Hard stop** | 4:00. If past **2:45** and not yet at the retry, press `T` anyway. |
| **If it breaks** | Section 6. Worst case: show the pre-recorded run. |

---

## 2. What the audience should walk away with

1. The carrier **committed** label L-901, and Northstar never found out. A timeout is not a failure. A timeout means *I don't know.*
2. Northstar's naive logic treated the timeout as a failure and **retried**: a new request with nothing to say "this is the same shipment".
3. The carrier did exactly what it was asked, twice: **L-902** now exists. One order, two labels.
4. The first request didn't fail. **Our observation of it failed.** And so: **retries need identity.**

Don't read logs aloud. The sequence diagram and the red second chip carry the story; the terminal is proof for the people who look.

---

## 3. Stage setup

### 3.1 Screen layout

| Screen | Content |
| --- | --- |
| **Projector/Main** | Slides, and the browser at `http://localhost:7102` as the only other full-screen app. |
| **Laptop (presenter view)** | The run of show (section 5) or `DEMO-SCRIPT.md` and a small PowerShell prompt for the fallback commands (section 8.3). |

### 3.2 Browser

- Chrome or Edge, **F11**, no extensions, bookmarks bar hidden. Zoom **125–150%**; check at the real projector resolution (layout is built for 1080p and collapses to one column below about 1100 px).
- Theme: toggle (top right), **Dark** for a dark room or weak projector contrast, **Light** for a bright room. The choice is remembered.
- Open the page in its **own window**, so Alt+Tab goes straight between slides and demo. Rehearse the switch.

### 3.3 Machine

- Windows **Do Not Disturb / Focus** on; notifications and Teams closed; mains power, high-performance plan.
- Ports **7102** and **7202** free.

### 3.4 Take a safety net

During rehearsal, once:

- [ ] **Screen recording (30–60 s)** of one full run, 1080p: `demo2-good-run.mp4`, ideally as a hidden backup slide.
- [ ] **Three screenshots:** (a) starting state, (b) after the timeout (red X, TIMEOUT note, one chip), (c) final state (two chips, red counter, debrief card).

---

## 4. Pre-flight checklist

### Night before / morning of
- [ ] `Start-Demo.ps1` builds cleanly (restore needs internet the first time; do it on good Wi-Fi, not at the venue).
- [ ] Full run, twice, back to back: `S` → timeout → `T` → two labels → `R` → `S` again. The second run must behave like the first.
- [ ] Control run: `R`, `C`. One request, one label, green, no timeout.
- [ ] Time one run with a stopwatch while speaking the script. Target **3:30**. Note where you gain or lose time.
- [ ] Safety-net recording and screenshots captured (3.4).
- [ ] Reboot test: start from cold with `Start-Demo.ps1`. Know how long it takes.

### 60 minutes before
- [ ] `Start-Demo.ps1` running; two windows open (**Demo 2 - Mock carrier**, **Demo 2 - Northstar web client**) with no errors.
- [ ] Browser at `http://localhost:7102`; pills green: **Carrier API · Live feed**.
- [ ] One full rehearsal run; then press `R`.

### 10 minutes before
- [ ] Do Not Disturb on. Browser full screen at the rehearsed zoom and theme.
- [ ] Press `R`. Confirm **0 labels**, attempts say *No requests yet*, wait meter says *Northstar is idle*.
- [ ] Press `L` to clear the terminal so the first thing the audience sees is real.
- [ ] Alt+Tab rehearsal: slides → browser → slides.

### Final check (at the lectern, during slide 16)
- [ ] Pills green. Zero labels. Terminal empty. **Don't touch anything else.**

---

## 5. Run of show

Times from the speaker script. The spoken lines are the speaker script's wording; **bold** lines are the ones to land.

### 5.0 Slide 17, "Let's make the outcome unknowable" (21:45–22:00)

> Let's reproduce that one too. The carrier will commit the label... and then wait longer than Northstar is willing to wait for the response.

**Action on the last sentence:** Alt+Tab to the browser. Don't click yet.

### 5.1 Execute — 22:00–23:15 (75 s)

**On screen:** empty sequence diagram with two lanes (Northstar, Carrier), wait meter idle, **0** labels, empty terminal. The cue under the buttons reads *Order ready. Press Send ship request.*

> Northstar sends the request.

**Action:** press **Send ship request** (or `S`).

What happens, in order:

| Step | Terminal | Diagram | Labels |
| --- | --- | --- | --- |
| 1 | `$ ship --fault CommitThenDelay`, `REQUEST #1 POST /labels …` | Blue arrow Northstar → Carrier; **wait meter** starts filling (0 → 5 s) | 0 |
| 2 | `RECEIVED …`, `COMMITTED label L-901 created …` (amber) | Green note on the Carrier lane: **creates L-901** | **1** (chip L-901, green) |
| 3 | `STALLING L-901 is committed, but the response is held back 10000 ms` (red) | Dashed amber arrow Carrier → Northstar: *201 Created L-901 · held back* | 1 |
| 4 | `TIMEOUT #1 no response after 5000 ms. Did it work? We cannot tell.` (red) | Meter turns red; the dashed arrow turns red with a **✕**; red note on Northstar: **TIMEOUT · outcome unknown** | 1 |

> Watch the carrier side.
> Label L-901 is created.
> The carrier has committed the effect.
> But Northstar is still waiting.
> And...

**Pause until the meter turns red (about 5 s after `S`).**

> **timeout.**

**Gesture:** point at the green *creates L-901* note, then at the red TIMEOUT note. The contrast between the two *is* the point: the effect happened; Northstar can't see it.

### 5.2 Retry — 23:15–24:15 (60 s)

The cue now reads *A timeout does not mean failure. It means: I don't know.* and **Naive retry** is enabled (it stays greyed out until a timeout has happened).

> Our naïve retry logic says: "That failed. Try again."

**Action:** press **Naive retry** (or `T`).

| Step | Terminal | Diagram | Labels |
| --- | --- | --- | --- |
| 5 | `$ retry`, `RETRY the request failed, so try again (backoff 1000 ms)` (amber) | Amber note on Northstar: *failed? just try again* | 1 |
| 6 | `REQUEST #2 POST /labels … (will wait 5000 ms)` | Amber arrow Northstar → Carrier: *POST /labels · attempt 2*; meter restarts | 1 |
| 7 | `RECEIVED …`, `COMMITTED label L-902 created …` | Red note on Carrier: **creates L-902** | **2** (chip L-902, red; card red) |
| 8 | `RESPONDED 201 Created L-902`, `RESPONSE #2 201 Created label=L-902 (… ms)` (green) | Green arrow Carrier → Northstar: *201 Created L-902*; meter turns green | 2 |

The page then settles: the labels card gets a red border and *One order. Two labels.*, the attempts list shows **#1 Timed out after 5.0 s** and **#2 201 Created L-902**, and a **debrief card** appears.

> New request.
> Carrier accepts it.
> And now we have **L-902.**

**Then stop talking for three seconds.** Point at the red **2** and the two chips.

*(Optional extra beat: about 10 s after the first request, the terminal adds `RESPONSE LOST the client had already given up; the 201 for L-901 went nowhere`. If it lands during your debrief, you can point at it: "and there is the carrier answering a client that's long gone.")*

### 5.3 Debrief — 24:15–25:30 (75 s)

Stay on the red screen, or go back to **slide 18, "The second lie."**

> The first request didn't fail.
> **Our observation of the first request failed.**
> That's a very different problem.
> And now Riley has learned something else:
> Retries need more than backoff.
> **Retries need identity.**

The debrief card on screen says the same thing, so you can read it instead of switching away if you're short of time.

**Don't:** fix anything on screen, add an idempotency key, or run the control case in the main flow. Slide 19 introduces operation IDs, and Demo 3 shows the carrier honoring them. Keep this one deliberately unfixed.

### 5.4 Optional: the control run (only if asked, or if you have 30 s spare)

Press `R`, then `C` (**Send clean**). One request, one response in a few milliseconds, one label, green, no timeout.

> Same code, same carrier. No stall. It looks perfectly correct. The retry logic is fine, right up until an answer goes missing.

---

## 6. When things go wrong

### 6.1 Decision tree

| You see | Do |
| --- | --- |
| Nothing happens after `S` | Look at the **Carrier API** pill. Red → carrier window closed or crashed: restart `Start-Demo.ps1` (Rescue C if it takes more than 20 s). Green → wait 5 s, press `R` then `S`. |
| Request answered in milliseconds (green, no timeout) | The stall didn't fire (wrong button `C`, or it already fired for this order). Press `R`, then `S`. |
| Naive retry is greyed out | Northstar has no timed-out attempt to retry (maybe you pressed `C`, or the request hasn't timed out yet). Wait for the red meter, or `R` and `S`. |
| Second label already there before `T` | Leftover state. Press `R`, `S`. Say "let me start that clean." |
| Terminal empty, but the diagram and labels move | The carrier can't reach the web client's event feed. Keep going; the counter is the proof. |
| Page frozen / **Live feed** pill red | F5. Backlog and state reload by themselves. |
| Port 7102 or 7202 in use | Previous run still going. Close the old windows, then `Start-Demo.ps1`. |

### 6.2 Rescue levels

| Level | When | What | What you say |
| --- | --- | --- | --- |
| **A. Retry** | A hiccup in the first 30 s | `R`, then `S` | "Let me reset and run that again." |
| **B. PowerShell fallback** | Web page misbehaving, services fine | Commands in 8.3 | "The page is a convenience; here's the raw version." |
| **C. Recording** | Services won't start in 30 s | Play `demo2-good-run.mp4` | "I'll show you a run I captured earlier." |
| **D. Screenshots** | Everything down | Screenshots (b) then (c) | Narrate it. The point is the two labels. |

Never debug in front of the audience for more than about 20 seconds.

### 6.3 If you're running long

| Planned | Hard stop | Cut |
| --- | --- | --- |
| 3:30 | 4:00 | Shorten the execute lines to "Northstar sends the request. The carrier commits. Northstar times out." Press `T` the moment the meter goes red. Read the debrief card instead of switching back to the slide. |

---

## 7. Likely questions (short answers)

| Question | Answer |
| --- | --- |
| **"Just don't retry then?"** | Then if the carrier never got the request, the customer's replacement never ships. Both choices are wrong without more information: that's the unknown-outcome state. |
| **"Use a longer timeout."** | It shrinks the window; it can't close it. Any finite timeout can expire just before a response lands. |
| **"Isn't a retry safe if it's an HTTP retry policy?"** | Automatic retries are only safe for operations that are idempotent. `POST /labels` isn't, unless you give it identity. |
| **"Can't Northstar just ask the carrier whether the label exists first?"** | Yes, that's reconciliation. It's a useful repair and recovery tool (Demo 4), but it's racy as the only guard: check-then-act has its own window. |
| **"Does a real carrier do this?"** | Real APIs and payment APIs commonly accept an idempotency key for exactly this reason. This one doesn't, which is the point of the demo. |
| **"Why does the carrier keep going after the client left?"** | Servers generally finish work already committed; the client disconnecting doesn't undo it. The demo shows that explicitly (the `RESPONSE LOST` line). |
| **"Where does Service Bus fit in?"** | It was Demo 1's failure window. This one has no queue: it's the same unknown-outcome problem on a plain request/response call. |

---

## 8. Technical reference

### 8.1 What's in the box

| Piece | Purpose |
| --- | --- |
| `src/Demo2.CarrierApi` | Mock carrier (ASP.NET Core minimal API, port **7202**). `POST /labels` creates a label every time; with `X-Demo-Fault: CommitThenDelay` it commits, then holds the response back (once per order). `GET /labels`, `POST /admin/reset`. Posts its log lines to the web client (best effort). |
| `src/Demo2.Web` | Northstar's naive shipping client plus the UI (ASP.NET Core, port **7102**): buttons, wait meter, animated sequence diagram, labels panel, attempts list, live terminal. Light and dark. |
| `src/Demo2.Shared` | Contracts and event types shared by both. |
| `Start-Demo.ps1` | One-command start. |

| Setting | Value | Where |
| --- | --- | --- |
| Client timeout | 5000 ms | `src/Demo2.Web/appsettings.json` (`Northstar:TimeoutMs`) |
| Retry backoff | 1000 ms | `Northstar:RetryBackoffMs` |
| Carrier stall | 10000 ms (must be longer than the timeout) | `src/Demo2.CarrierApi/appsettings.json` (`Carrier:StallMs`) |
| Order | `NS-10482`; labels start at `L-901` | |
| Ports | web client `7102`, carrier `7202` | `Urls` in each `appsettings.json` |

Override any of these in `appsettings.local.json` (git-ignored) next to each project's `appsettings.json`, or with `DEMO2_…` environment variables (for example `DEMO2_Northstar__TimeoutMs=3000`).

**How the failure is injected:** the first request carries `X-Demo-Fault: CommitThenDelay`. The carrier creates the label, then sleeps for `StallMs` before responding, so Northstar's `HttpClient` gives up first. The fault fires **once** per order, so the retry is answered immediately. Nothing is disrupted: the network, the carrier and the client all behave correctly.

**Why the client is naive on purpose:** on a timeout, it simply sends a new request. The `X-Request-Id` header changes on every attempt (for the logs), and the carrier does not use it to de-duplicate. There is no operation identity.

**Where the page's data comes from:** the terminal shows the real log lines (Northstar's own, plus the carrier's posted to `/api/events`). The labels panel is read from the carrier's `GET /labels` every 400 ms, so it shows what the carrier actually holds, not what Northstar believes.

### 8.2 Starting the demo

```powershell
# from the Demos folder
.\Demo2-CarrierAlreadyDidIt\Start-Demo.ps1
```

Builds, then starts the carrier (7202) and the web client (7102) in their own windows and opens the browser. Switches: `-NoBrowser`, `-NoBuild`. No emulators required (`..\Start-AllDemos.ps1` starts them anyway for the other demos). Requires the .NET 10 SDK.

### 8.3 PowerShell fallback (no web page)

```powershell
# reset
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

### 8.4 Web client controls

| Control | Key | Action |
| --- | --- | --- |
| Reset order | `R` | Clears the carrier's labels and Northstar's attempts; starts a new run in the terminal |
| Send ship request | `S` | First request with the commit-then-stall fault |
| Naive retry | `T` | After a timeout only: backoff, then a new request |
| Send clean | `C` | Control run, no fault |
| Clear terminal | `L` | Clears the log pane (state is untouched) |
| Theme | | Cycles system → light → dark |

The **Carrier API** pill is a TCP reachability check every 3 s; **Live feed** is the browser's event stream to the web client.

---

## 9. Troubleshooting

| Symptom | Likely cause | Quick fix |
| --- | --- | --- |
| Carrier API pill red | Carrier not running | Run `Start-Demo.ps1`, or `dotnet run --project src/Demo2.CarrierApi` |
| Reset fails ("could not reach the carrier") | Carrier not running or wrong port | Check `Carrier:BaseUrl` (`http://localhost:7202`) |
| Request answered in milliseconds | Stall didn't fire | `R`, then `S` (not `C`) |
| Naive retry greyed out | No timed-out attempt | Wait for the timeout, or `R`, `S` |
| Terminal empty, diagram works | Carrier can't reach `/api/events` | Is the web client on 7102? Check `Demo:EventSink` in the carrier's `appsettings.json` |
| Timeout fires too early or never | Settings changed | `TimeoutMs` must be smaller than `StallMs` |
| Port 7102 or 7202 in use | Previous run still going | Close the old windows |
| Build fails on first run | Packages not restored / SDK missing | Install the .NET 10 SDK; run once with internet |

---

## 10. Where this leads

The same order, the same unknown outcome, and the same naive retry are the "before" picture. **Demo 3** replays the carrier problem against the hardened design: a stable `OperationId` (for example `Ship:NS-10482:v3`) travels in the `Idempotency-Key` header, so the carrier recognizes the retry and returns the original result, and Northstar's inbox, expected version and outbox absorb redeliveries and stale commands. **Demo 4** repairs the two-label mess this demo leaves behind. Demo 2 stays deliberately unfixed.
