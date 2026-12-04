# Demo 4 — Recovery — Facilitator guide

**Talk:** *Idempotency, Exactly-Once, and Other Lies We Tell Ourselves*
**Slot:** 50:30–55:00 into the talk (planned **4:15**, **hard stop 4:30**). Follows slide 32, "Reliability includes repair." Slide 33, "Riley repairs the incident," is on screen as you start. Leads into slide 34, "This is not rollback."
**The question:** *The incident already happened. Can the system explain what happened, and repair it safely?*
**The one image that must land:** the verdict flipping from a red **MISMATCH** (Northstar 2, carrier 2 active labels, expected 1) to a green **CONSISTENT** (1, 1, 1).

> **Which document is which:** [`DEMO-SCRIPT.md`](DEMO-SCRIPT.md) is the on-stage, step-by-step script with the exact words. **This guide** is everything around it: setup, checklists, rescue plans, timing, Q&A, and reference. [`README.md`](README.md) is for attendees reviewing the demo on their own.

This demo is **self-contained**: its own solution, Cosmos DB database (`demo4`), mock carrier and ports. It needs only the Cosmos DB emulator. No Service Bus, no Azure Functions host, and no Azurite (see [`../EMULATORS.md`](../EMULATORS.md)).

---

## 1. One-page cheat sheet (print this)

| | |
| --- | --- |
| **Start** | `Demos\Start-Emulators.ps1`, then `Demos\Start-AllDemos.ps1` (all four demos at once; a single demo: `Demos\Demo4-Recovery\Start-Demo.ps1`). Then follow `DEMO-SCRIPT.md`. |
| **Open** | `http://localhost:7104` (browser full screen, F11) |
| **Keys** | `R` seed the incident · `C` reconcile · `P` plan repair · `A` apply repair · `V` reconcile again · `Y` replay repair · `K` apply, then crash · `S` old plan arrives · `L` clear terminal |
| **Before you walk on** | Press `R`. Northstar **Reserved 2 · Version v7**, carrier **L-901 and L-902 Active**, verdict **NOT RECONCILED**. All three status pills green. |
| **Cue 1 (slide 33)** | Alt+Tab to the browser. Press `C`. Say the **Reconcile** lines. Land "**comparing durable evidence.**" |
| **Cue 2** | Press `P`. Say the **Proposed repair** lines. Land "**repair commands can be retried too.**" |
| **Cue 3** | Press `A`. Say the **Execute** lines. Watch the four plan boxes tick. |
| **Cue 4** | Press `V`. Land "**Consistent.**" |
| **Hard stop** | 4:30. If you are past **2:00** when you reach Reconcile, use the pre-roll (section 6.3). |
| **If it breaks** | Section 6. Worst case: show the pre-recorded run. |

---

## 2. What the audience should walk away with

1. **Reconciliation compares durable evidence.** Northstar's own record, the carrier's record, and the intended business state. It does not guess from one log line.
2. **A repair is a plan first.** The plan changes nothing. You can read it, and you can refuse it.
3. **A repair is a business operation with its own identity.** A stable `RepairId` and an expected order version, because repair commands can be retried (and can be stale) too.
4. **Both sides get fixed, and a crash between them is survivable.** The Northstar half commits in one transaction; the carrier half is idempotent; a repair record says how far it got.
5. **The proof is reconciling again.** Not "the repair ran", but "the three views now agree."

The design in one breath: *one atomic Northstar commit (order, repair record, audit), then an idempotent carrier call, then mark the repair complete.* The system can explain what happened and safely recover.

---

## 3. Stage setup

### 3.1 Screen layout

| Screen | Content |
| --- | --- |
| **Projector/Main** | Slides, and the browser at `http://localhost:7104` as the only other full-screen app. |
| **Laptop (presenter view)** | The run of show (section 5) or `DEMO-SCRIPT.md`. |

### 3.2 Browser

- Chrome or Edge, **F11**, no extensions, bookmarks bar hidden. Zoom **125–150%**; check at the real projector resolution. Layout is built for 1080p and collapses to one column below about 1100 px.
- Theme: toggle (top right). **Dark** for a dark room, **Light** for a bright one. The choice is remembered.
- Open the page in its **own window**, so Alt+Tab goes straight between slides and demo. Rehearse the switch.

### 3.3 Machine

- Windows **Do Not Disturb / Focus** on; notifications and Teams closed; mains power, high-performance plan.
- Docker Desktop running and the Cosmos emulator healthy before you plug in. Ports **7104** and **7204** free.

### 3.4 Take a safety net

During rehearsal, once:

- [ ] **Screen recording (about 90 s)** of one complete C → P → A → V run, 1080p: `demo4-good-run.mp4`, ideally as a hidden backup slide.
- [ ] **Three screenshots:** (a) the seeded incident, (b) after `C` (red MISMATCH with two findings), (c) after `V` (green CONSISTENT, debrief card).

---

## 4. Pre-flight checklist

### Night before / morning of
- [ ] `Start-Demo.ps1` builds cleanly (restore needs internet the first time).
- [ ] Full run twice back-to-back: `R`, `C`, `P`, `A`, `V`, then `R` again. The second run must match the first.
- [ ] Check the end state after each run: **Reserved 1 · Version v8 · L-901 Active · L-902 Cancelled · repair record COMPLETED · four audit entries · CONSISTENT**, debrief card visible.
- [ ] Time one run while speaking the script. Target **4:15**. Note where you gain or lose time.
- [ ] Rehearse the pre-roll (6.3) once, so you can switch to it without thinking.
- [ ] Safety-net recording and screenshots captured (3.4).
- [ ] Reboot test: start from cold. Know how long it takes (emulator, then `Start-Demo.ps1`).

### 60 minutes before
- [ ] Docker running; emulator up. `Start-Demo.ps1` running; two windows open (**Mock carrier**, **Web client**) with no errors.
- [ ] Browser at `http://localhost:7104`; pills green: **Cosmos DB · Carrier API · Live feed**.
- [ ] One full rehearsal run; then press `R`.

### 10 minutes before
- [ ] Do Not Disturb on. Browser full screen at the rehearsed zoom and theme.
- [ ] Press `R`. Confirm Northstar **Reserved 2, v7**, carrier **L-901 and L-902 Active**, verdict **NOT RECONCILED**, repair record **None**, audit **Empty**.
- [ ] Press `L` to clear the terminal.
- [ ] Alt+Tab rehearsal: slides → browser → slides.

### Final check (at the lectern, during slide 32)
- [ ] Pills green. Both panels red (2 and 2 active labels). Terminal empty. **Don't touch anything else.**

---

## 5. Run of show

Times from the speaker script. The spoken lines are the speaker script's wording; **bold** lines are the ones to land. Talk to the screen, not over it: each step takes a moment.

### 5.0 Slide 33, "Riley repairs the incident" (50:30–50:45)

> Let's go back to Riley's original order and finish the incident.

**Action on the last sentence:** Alt+Tab to the browser. Don't click yet.

**On screen:** three columns. **Northstar · Cosmos DB** on the left: a red **2** (reserved, *expected 1*), Requested 1, Order version **v7**. The centre says **NOT RECONCILED**. **Carrier** on the right: **L-901** and **L-902**, both green *Active*, Active labels **2** (*expected 1*). The cue reads *The damage is done. Press Reconcile (C) to look at all three views.*

### 5.1 Reconcile — 50:45–52:00 (75 s)

**Action:** press **C, Reconcile**.

| Terminal | Screen |
| --- | --- |
| `$ reconcile --order NS-10482` | – |
| `NORTHSTAR order=NS-10482 requested=1 reserved=2 version=7` | – |
| `CARRIER labels: L-901 Active, L-902 Active` | – |
| `EXPECTED reserved=1 active labels=1` | – |
| `RESULT MISMATCH. 2 finding(s): RESERVATION_MISMATCH; DUPLICATE_LABEL` (red) | Centre turns red: **MISMATCH**, with two findings: *Reservation does not match the request* and *More than one active label* |

> Northstar says two units are reserved.
> The carrier says two labels exist.
> Our intended business state says there should be one of each.
> So reconciliation classifies this order as a mismatch.
> Notice that we're not guessing from one log line.
> **We're comparing durable evidence.**

*(Gesture: left panel, right panel, then the red verdict in the middle. Three views, one disagreement.)*

### 5.2 Proposed repair — 52:00–53:00 (60 s)

**Action:** press **P, Plan repair**.

| Terminal | Screen |
| --- | --- |
| `$ plan` | – |
| `PROPOSED repair:NS-10482:001 guarded by expectedVersion=7 (order moves v7 to v8)` | *Proposed repair* card: `repair:NS-10482:001 · guard: expectedVersion 7 → v8` |
| `[ ] Preserve L-901`, `[ ] Cancel duplicate L-902`, `[ ] Release 1 excess unit(s)`, `[ ] Record the repair` | Four unticked boxes, in that order |

> The repair plan is:
> preserve the valid label,
> cancel the duplicate,
> release the excess reservation,
> and record why we did it.
> And this repair gets its own stable identity and expected order version.
> **Because repair commands can be retried too.**

**Gesture:** point at `repair:NS-10482:001` and at `expectedVersion 7`. Nothing has changed yet: say so if it helps ("a plan changes nothing").

### 5.3 Execute — 53:00–54:00 (60 s)

**Action:** press **A, Apply repair**.

| Step | Terminal | Screen |
| --- | --- | --- |
| 1 | `$ repair --id repair:NS-10482:001 --expected-version 7` | – |
| 2 | `COMMITTED repair:NS-10482:001: order v7 to v8, reserved 2 to 1. One transaction: order + repair record + audit.` (amber) | Northstar panel: reserved **2 → 1**, version **v7 → v8**, panel turns green. Boxes **Release** and **Record the repair** tick. Repair record appears (*COMMITTED*), then audit entry `REPAIR_COMMITTED` |
| 3 | `CALL POST /labels/L-902/cancel Idempotency-Key=repair:NS-10482:001:L-902`, then the carrier's `RECEIVED …` and `CANCELLED label L-902 is now Cancelled` (amber) | **L-902** is struck through and greyed (*Cancelled*); Active labels **1**; box **Cancel duplicate L-902** ticks |
| 4 | `COMPLETE repair:NS-10482:001: Northstar and carrier repaired. Reconcile again to prove it.` (green) | Record flips to **COMPLETED**; **Preserve L-901** ticks; audit gains `LABEL_CANCELLED` and `REPAIR_COMPLETED` |

> Apply repair.
> Order version advances.
> Excess reservation released.
> Duplicate label cancellation recorded.
> Audit entry created.

*(Gesture: left panel (2 → 1, v7 → v8), right panel (L-902 struck through), then the audit list.)*

Note the verdict in the middle is now dimmed with **Out of date. The world changed. Reconcile again.** That is on purpose: a verdict is a photograph.

### 5.4 Reconcile again — 54:00–55:00 (60 s)

**Action:** press **V, Reconcile again**.

| Terminal | Screen |
| --- | --- |
| `$ reconcile --order NS-10482` | – |
| `NORTHSTAR … requested=1 reserved=1 version=8`, `CARRIER labels: L-901 Active, L-902 Cancelled`, `EXPECTED reserved=1 active labels=1` | – |
| `RESULT CONSISTENT. Northstar, carrier and expected state agree.` (green) | Centre turns green: **CONSISTENT**. Both panels green. The **debrief card** appears |

> Now run reconciliation again.
> Northstar says one.
> Carrier says one active label.
> Expected state says one.
> **Consistent.**
> That's the end of Riley's incident.
> Not because nothing failed.
> **Because the system could explain what happened and safely recover.**

Advance to **slide 34, "This is not rollback."**

**Don't:** run the retry-safety buttons (`Y`, `K`, `S`) in the main flow. They are for Q&A and rehearsal (section 7).

---

## 6. When things go wrong

### 6.1 Decision tree

| You see | Do |
| --- | --- |
| Nothing happens after `C` | Look at the pills. **Cosmos DB** or **Carrier API** red → Rescue B. Both green → wait 3 s, then `R` and `C` again. |
| `C` says "No order found. Press Reset first." | Press `R`, then `C`. Say "let me start that clean." |
| `C` says `RESULT CONSISTENT` straight away | A previous run left it repaired. Press `R`, then `C`. |
| `P` says "Nothing to plan yet. Run Reconcile first." | You skipped `C`. Press `C`, then `P`. |
| `A` says "No plan yet." | Press `P` first (and `C` before it). |
| `A` logs `DUPLICATE … already recorded as Completed` | You already applied this repair. That is the retry-safety behaviour working. Say so, or `R` and rerun. |
| `A` logs `REJECTED … stale` | The order changed since the plan. Press `C`, `P`, `A` again. |
| The carrier panel never shows L-902 cancelled but the terminal says `CANCELLED` | The snapshot will catch up within a second. If not, F5 (state reloads). |
| Terminal lines missing from the carrier (`car`) | The carrier can't reach the web client's event feed. Keep going; the panels are the proof. |
| Page frozen / **Live feed** pill red | F5. Backlog and state reload by themselves. |

### 6.2 Rescue levels

| Level | When | What | What you say |
| --- | --- | --- | --- |
| **A. Retry** | A hiccup in the first 30 s | `R`, then `C` | "Let me reset and run that again." |
| **B. Restart one piece** | One window crashed | Close it, rerun `Start-Demo.ps1 -NoBuild` (it only starts what isn't already listening) | "One moment while I restart a component." (Keep it under 30 s.) |
| **C. Recording** | Emulator won't recover in 30 s | Play `demo4-good-run.mp4` | "I'll show you a run I captured earlier." Same script, same lines. |
| **D. Screenshots** | Everything down | Screenshots (b) then (c) | Narrate it. The point is the red-to-green verdict. |

Never debug in front of the audience for more than about 20 seconds.

### 6.3 If you're running long (speaker-script guardrail: "Show precomputed reconciliation result and execute only the repair")

| Planned | Hard stop | Pre-roll |
| --- | --- | --- |
| 4:15 | 4:30 | **Before you walk on:** press `R`, then `C`, then `P`. The screen already shows the red **MISMATCH** and the proposed repair. On stage, say the **Reconcile** and **Proposed repair** lines pointing at what is already there ("here is the result we computed earlier"), then press **A** and **V** live. |

Use this if you are past **2:00** when you reach the Reconcile section, or if you want the safest possible run. Keep `V` live: the proof (reconciling again) is the point.

---

## 7. Retry safety (Q&A, or if you finish early)

These three buttons answer "what if the repair itself fails or is retried?" They are not part of the 4:15 flow.

| Button | Do this after | What you see | Say |
| --- | --- | --- | --- |
| **Replay repair** (`Y`) | A completed repair (`A`, `V`) | `DUPLICATE repair:NS-10482:001 is already recorded as Completed. Nothing changed (order stays v8).` Order stays v8, no new audit. | "The repair has an identity. Applying it twice changes nothing." |
| **Old plan arrives** (`S`) | A completed repair | `A second repairer arrives with an old plan …` then `REJECTED repair:NS-10482:002: planned against v7 but the order is v8 …`. A `REPAIR_REJECTED_STALE` audit entry appears. | "A repair planned against old state is refused. Same guard as Demo 3's stale command." |
| **Apply, then crash** (`K`) | `R`, `C`, `P` (instead of `A`) | `COMMITTED …` then `CRASH repairer died after the Northstar commit, before it called the carrier. L-902 is still Active.` Northstar is fixed (reserved 1, v8); **L-902 is still Active**; the repair record says **COMMITTED**, not COMPLETED. Press `C`: reconcile finds only the label problem. Press `Y`: `RESUME … finishing the carrier side only`, then `COMPLETE`. | "A repair is two writes in two systems. The repair record says how far it got, so a crash between them is not a new incident." |

After `K` and `Y`, press `V` and you are back at **CONSISTENT**.

---

## 8. Likely questions (short answers)

| Question | Answer |
| --- | --- |
| **"Is this rollback?"** | No. It is a compensating business operation: release the reservation, cancel the extra label, record why. That is the next slide. |
| **"Why a repair ID and an expected version?"** | Repairs can be retried and can be stale. The ID makes a retry a no-op; the expected version refuses a plan made against old state. Same two ideas as Demo 3. |
| **"What if the repair crashes halfway?"** | Press `K` to show it. The Northstar half is atomic, the carrier cancel is idempotent, and the repair record (`Committed` vs `Completed`) tells a retry exactly where to resume. |
| **"Why cancel L-902, not L-901?"** | The plan keeps the earliest active label, the one the customer may already have seen. It is a rule the plan states and a person can review before applying. |
| **"What if reconciliation can't decide?"** | Then it should not repair. The demo's only unrepairable finding is `MISSING_LABEL` (no active label): it reports it and plans nothing for it. Ambiguity goes to a person. |
| **"Should repair run automatically?"** | That is a policy choice. Plan-then-apply is deliberate here: the plan is reviewable, and the guard protects you if the world moves between plan and apply. |
| **"Why does the verdict dim after the repair?"** | A verdict is a snapshot of evidence. Once the evidence changes, the old verdict is stale, so the page says so and asks you to reconcile again. |

---

## 9. Technical reference

### 9.1 What's in the box

| Piece | Purpose |
| --- | --- |
| `src/Demo4.CarrierApi` | Mock carrier (ASP.NET Core minimal API, port **7204**). `GET /labels`, `POST /labels/{id}/cancel` (idempotent: cancelling twice is a no-op, answered with `Idempotent-Replayed: true`), `POST /admin/seed` (creates the two labels), `POST /admin/reset`. |
| `src/Demo4.Web` | The UI and the recovery logic (ASP.NET Core, port **7104**): Reconcile, Plan, Repair, retry-safety buttons, before/after panels, plan checklist, repair record and audit lists, live terminal. Light and dark. |
| `src/Demo4.Shared` | Cosmos documents (order, repair record, audit), carrier label, event type and the emulator-aware Cosmos client factory. |
| `Start-Demo.ps1` | One-command start. |

| Resource | Name |
| --- | --- |
| Cosmos DB database / container | `demo4` / `order-workflow` (partition key `/orderId`) |
| Order | `NS-10482`, Requested 1, Reserved 2, **version 7** at reset (the damage is seeded) |
| Carrier labels | `L-901`, `L-902` (both Active at reset) |
| Repair ID | `repair:NS-10482:001` (the next free number at plan time) |
| Ports | Web client `7104`, carrier `7204` |

### 9.2 How reconcile, plan and repair work

See `src/Demo4.Web/Reconciler.cs`.

1. **Reconcile** (read-only). Reads the order from Cosmos DB and the labels from the carrier, then compares them with the intended state (reserved = requested, exactly one active label). Findings: `RESERVATION_MISMATCH`, `DUPLICATE_LABEL`, `MISSING_LABEL`.
2. **Plan** (read-only). From the last reconcile: keep the earliest active label, cancel the other active labels, release the excess reservation, record the repair. The plan carries a `RepairId` and an `ExpectedVersion` (the order version that was reconciled).
3. **Repair.**
   - If a repair record with that `RepairId` exists: `Completed` means **DUPLICATE** (nothing changes); `Committed` means **RESUME** (finish the carrier side only).
   - If the order's version is not the `ExpectedVersion`: **REJECTED (stale)**, plus an audit entry.
   - Otherwise one Cosmos DB **transactional batch** in the order's partition: replace the order (reservation released, version + 1, guarded by its **ETag**), create the **repair record** (its id is the `RepairId`, so a second commit conflicts), create the **audit** entry.
   - Then call the carrier to cancel each duplicate label with `Idempotency-Key = {RepairId}:{labelId}`, add audit entries, and mark the repair record **Completed**.

### 9.3 Starting the demo

```powershell
# from the Demos folder
.\Start-Emulators.ps1
.\Demo4-Recovery\Start-Demo.ps1
```

Or `.\Demo4-Recovery\Start-Demo.ps1 -StartEmulators`; or `.\Start-AllDemos.ps1` for every demo. The script builds, checks that the Cosmos DB emulator is running, opens two windows (carrier, web client) and the browser. Switches: `-StartEmulators`, `-NoBrowser`, `-NoBuild`.

Requires Docker (for the emulator), the .NET 10 SDK and PowerShell. Emulator install and start-up details: [`../EMULATORS.md`](../EMULATORS.md). `Microsoft.Azure.Cosmos` floats on `3.*`, so pin it once you're happy with a build.

### 9.4 Web client controls

| Control | Key | Action |
| --- | --- | --- |
| 1 · Seed the incident | `R` | Clears the order's partition, seeds the order at **version 7** (requested 1, reserved 2), resets the carrier and creates **L-901** and **L-902** |
| 2 · Reconcile | `C` | Compares Northstar, the carrier and the expected state |
| 3 · Plan repair | `P` | Proposes the repair from the last reconcile |
| 4 · Apply repair | `A` | Executes the planned repair (posting it again is a retry) |
| 5 · Reconcile again | `V` | Same as 2, for the proof |
| Replay repair | `Y` | Re-applies the same plan (duplicate, or resumes a half-done repair) |
| Apply, then crash | `K` | Applies the repair but stops after the Northstar commit |
| Old plan arrives | `S` | Applies a repair planned against the old version (refused) |
| Clear terminal | `L` | Clears the log pane (state is untouched) |
| Theme | | Cycles system → light → dark |

The pills are TCP reachability checks every 3 s (**Cosmos DB**, **Carrier API**); **Live feed** is the browser's event stream to the web client.

### 9.5 Configuration

Committed settings already point at the local emulator:

- Web client: `src/Demo4.Web/appsettings.json` (override with `appsettings.local.json`, git-ignored, or `DEMO4_…` environment variables)
- Carrier: `src/Demo4.CarrierApi/appsettings.json`

The emulator connection string uses the well-known public development key, so nothing secret is committed.

---

## 10. Troubleshooting

| Symptom | Likely cause | Quick fix |
| --- | --- | --- |
| `Start-Demo.ps1` says the Cosmos DB emulator is "not running" | Emulator not started | `..\Start-Emulators.ps1` (see `..\EMULATORS.md`) |
| Cosmos connection or certificate errors | Scheme mismatch (Windows emulator `https://`, Linux container `http://`) | Fix the scheme in `src/Demo4.Web/appsettings.json` (`..\EMULATORS.md`, section 5) |
| Cosmos DB / Carrier API pill red | That component isn't running | Check its window |
| Page shows dashes everywhere | No incident seeded yet | Press `R` |
| `C` shows `CONSISTENT` at the start | State from an earlier run | Press `R` |
| Carrier lines missing from the terminal | Carrier can't reach the web client | Is the web client up on 7104? `Demo:EventSink` in the carrier's `appsettings.json` |
| Port 7104 or 7204 in use | Previous run still going | Close the old windows |

---

## 11. Where this leads

Slide 34 names what Riley just did: **not rollback, but a compensating business operation**. Reserve inventory became release inventory; the extra label became a cancelled label; and the system kept a record of why.
