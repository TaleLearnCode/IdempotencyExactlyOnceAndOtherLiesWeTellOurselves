# Demo 4 — Recovery: stage script

**Slot:** 50:30–55:00 (planned 4:15, hard stop 4:30) · **Slide before:** 33, "Riley repairs the incident." · **Slide after:** 34, "This is not rollback."
**Landing line:** *Consistent.*
**The image to land:** the verdict flipping from red **MISMATCH** (Northstar 2, carrier 2 active labels, expected 1) to green **CONSISTENT** (1, 1, 1).

This is the script only. Setup, rescue plans, timing, and Q&A are in [`FACILITATOR-GUIDE.md`](FACILITATOR-GUIDE.md).

**How to read this script**

| Marker | Meaning |
| --- | --- |
| **DO** | Something you physically do. |
| **SHOW** | What is on screen, and what is happening behind it. You don't say this; it tells you what to expect. |
| **SAY** | The exact words. Each line break is a pause. **Bold** is the line to land. |

---

## Before the session (everything is already running)

You ran `Start-Emulators.ps1` and `Start-AllDemos.ps1`, and waited for all the windows to finish loading. Four browser tabs opened, one per demo.

**DO**

1. Move the Demo 4 tab (`http://localhost:7104`) into its **own window**. Full screen (F11). Zoom to your rehearsed level. Pick the theme.
2. Press **`R`** (Seed the incident). This plants the damage: it overwrites the order and the carrier's labels.
3. Confirm all of this on screen:
   - Three status pills green: **Cosmos DB · Carrier API · Live feed**.
   - Left panel (Northstar): a red **2** reserved (*expected 1*), Requested **1**, Order version **v7**.
   - Right panel (Carrier): **L-901** and **L-902**, both green **Active**. Active labels **2** (*expected 1*).
   - Center: **NOT RECONCILED**.
   - *Proposed repair* says **No plan yet.** Repair record says **None.** Audit says **Empty.**
4. Press **`L`** so the terminal is empty.
5. Alt+Tab back to the slides. Do not touch the demo again until slide 33.

If anything differs, stop and open the facilitator guide, section 6.

---

## Step 1 — Slide 33, "Riley repairs the incident" (50:30–50:45)

**DO** Slide 33 is on screen. Speak.

**SAY**

> Let's go back to Riley's original order
> and finish the incident.

**DO** On the last sentence, Alt+Tab to the browser. Don't click anything.

---

## Step 2 — Tour of the screen (50:45–51:00)

**SHOW:** The incident is seeded. Point at each part as you name it.

| Where | What it is |
| --- | --- |
| **Under the title** | Buttons **1 Seed the incident**, **2 Reconcile**, **3 Plan repair**, **4 Apply repair**, **5 Reconcile again**. Smaller buttons for retry safety (not used in the main flow). |
| **Left panel** | **Northstar · Cosmos DB**: units reserved, units requested, and the order version. |
| **Right panel** | **Carrier**: the shipping labels it holds, and how many are active. |
| **Centre** | The **verdict**. It will say MISMATCH or CONSISTENT after a reconcile. |
| **Right column** | *Proposed repair* (the plan), the **repair record**, and the **audit** list. |
| **Bottom** | The terminal: live log lines from the reconciler and the carrier. |

**SAY**

> Three views of the same order.
> On the left, what Northstar believes.
> On the right, what the carrier actually holds.
> In the middle, a verdict we haven't asked for yet.

---

## Step 3 — Reconcile (51:00–52:00)

**DO** Press **`C`** (Reconcile).

**SHOW**

1. Terminal: `$ reconcile --order NS-10482`.
2. `NORTHSTAR order=NS-10482 requested=1 reserved=2 version=7`.
3. `CARRIER labels: L-901 Active, L-902 Active`.
4. `EXPECTED reserved=1 active labels=1`.
5. `RESULT MISMATCH. 2 finding(s): RESERVATION_MISMATCH; DUPLICATE_LABEL` (red). The center turns red: **MISMATCH**, with two findings: *Reservation does not match the request* and *More than one active label*.

**SAY**

> Northstar says two units are reserved.
> The carrier says two labels exist.
> Our intended business state says there should be one of each.
> So reconciliation classifies this order as a mismatch.
> Notice that we're not guessing from one log line.
> **We're comparing durable evidence.**

**DO** While you say the first three lines, point at the left panel, the right panel, and the expected values. On the last two lines, point at the red verdict.

---

## Step 4 — Plan the repair (52:00–53:00)

**DO** Press **`P`** (Plan repair).

**SHOW**

1. Terminal: `$ plan`, then `PROPOSED repair:NS-10482:001 guarded by expectedVersion=7 (order moves v7 to v8)`.
2. The *Proposed repair* card shows `repair:NS-10482:001 · guard: expectedVersion 7 → v8`, and four unticked steps: **Preserve L-901**, **Cancel duplicate L-902**, **Release 1 excess unit(s)**, **Record the repair**.
3. Nothing else has changed. The order is still v7, reserved 2.

**SAY**

> The repair plan is:
> preserve the valid label,
> cancel the duplicate,
> release the excess reservation,
> and record why we did it.
> And this repair gets its own stable identity and expected order version.
> **Because repair commands can be retried too.**

**DO** Point at the four steps one by one as you read them. On the last two lines, point at `repair:NS-10482:001` and at `expectedVersion 7`.

---

## Step 5 — Apply the repair (53:00–54:00)

**DO:** Press **`A`** (Apply repair).

**SHOW** About 4 seconds, in this order:

1. Terminal: `$ repair --id repair:NS-10482:001 --expected-version 7`.
2. `COMMITTED repair:NS-10482:001: order v7 to v8, reserved 2 to 1. One transaction: order + repair record + audit.` (amber). Left panel: reserved **2 → 1**, version **v7 → v8**, panel turns green. The steps **Release** and **Record the repair** tick. The repair record appears as **COMMITTED**. The audit list gets `REPAIR_COMMITTED`.
3. `CALL POST /labels/L-902/cancel Idempotency-Key=repair:NS-10482:001:L-902`, then the carrier's `RECEIVED …` and `CANCELLED label L-902 is now Cancelled` (amber). Right panel: **L-902** is struck through and greyed. Active labels **1**. The step **Cancel duplicate L-902** ticks.
4. `COMPLETE repair:NS-10482:001: Northstar and carrier repaired. Reconcile again to prove it.` (green). The repair record flips to **COMPLETED**. **Preserve L-901** ticks. The audit list gains `LABEL_CANCELLED` and `REPAIR_COMPLETED`.
5. The center verdict dims and says **Out of date. The world changed. Reconcile again.** This is deliberate: a verdict is a photograph.

**SAY**

> Apply repair.
> Order version advances.
> Excess reservation released.
> Duplicate label cancellation recorded.
> Audit entry created.

**DO** As you say each line, point at: the version on the left (v7 to v8), the reserved number (2 to 1), the struck-through L-902, the repair record, then the audit list.

---

## Step 6 — Reconcile again (54:00–55:00)

**DO** Press **`V`** (Reconcile again).

**SHOW**

1. Terminal: `$ reconcile --order NS-10482`, then `NORTHSTAR … requested=1 reserved=1 version=8`, `CARRIER labels: L-901 Active, L-902 Cancelled`, `EXPECTED reserved=1 active labels=1`.
2. `RESULT CONSISTENT. Northstar, carrier and expected state agree.` (green). The center turns green: **CONSISTENT**. Both panels are green. The **debrief card** appears.

**SAY**

> Now run reconciliation again.
> Northstar says one.
> Carrier says one active label.
> Expected state says one.
> **Consistent.**
> That's the end of Riley's incident.
> Because nothing failed.
> **Because the system could explain what happened and safely recover.**

**DO** Point at the left panel, the right panel, then the green verdict as you say the three "says" lines. Pause two seconds on "Consistent."

**DO** Alt+Tab to the slides. Advance to **slide 34, "This is not rollback."**

**Don't:** press the retry-safety buttons on stage. They are for Q&A (below).

---

## If you are running long (precomputed version)

If you are past 2:00 when you reach Step 3, use this version instead. It needs one extra setup step **before** you walk on, in the "Before the session" section: after pressing `R` and confirming, also press **`C`** and then **`P`**. The screen now already shows the red MISMATCH and the proposed repair.

Then on stage:

1. Step 3: don't press anything. Say the Step 3 words while pointing at the result already on screen, prefixed by: *"Here's the reconciliation result we computed earlier."*
2. Step 4: don't press anything. Say the Step 4 words, pointing at the plan already on screen.
3. Steps 5 and 6: **press `A` and `V` live**, exactly as written. The repair and the proof are the point.

---

## Q&A extras (not part of the main flow)

Use these only if asked, "What if the repair itself fails or is retried?" Do them after the main flow, or after a fresh `R`, `C`, `P`.

| Question | DO | SHOW | SAY |
| --- | --- | --- | --- |
| "What if it's retried?" | After Step 6, press **`Y`** (Replay repair). | `DUPLICATE repair:NS-10482:001 is already recorded as Completed. Nothing changed (order stays v8).` The order stays v8. No new audit entry. | "The repair has an identity. Applying it twice changes nothing." |
| "What if the plan is out of date?" | After Step 6, press **`S`** (Old plan arrives). | `REJECTED repair:NS-10482:002: planned against v7 but the order is v8 …` A `REPAIR_REJECTED_STALE` audit entry appears. | "A repair planned against old state is refused. Same guard as the stale command in Demo 3." |
| "What if it crashes halfway?" | Press **`R`**, **`C`**, **`P`**. Then press **`K`** (Apply, then crash). Then **`C`**. Then **`Y`**. Then **`V`**. | After `K`: Northstar fixed (reserved 1, v8) but **L-902 still Active**, record says **COMMITTED**. After `C`: only the label problem is found. After `Y`: `RESUME … finishing the carrier side only`, then `COMPLETE`. After `V`: CONSISTENT. | "A repair is two writes in two systems. The repair record says how far it got, so a crash in between is not a new incident." |

---

## If something goes wrong

Never debug in front of the audience for more than 20 seconds. Quick fixes:

| You see | Do |
| --- | --- |
| Nothing happens after `C` | Check the pills. Green: wait 3 seconds, press `R`, then `C`. Say: "Let me reset and run that again." |
| `C` says **CONSISTENT** at the start | Leftover state. Press `R`, then `C`. Say: "Let me start that clean." |
| `C` says "No order found" | Press `R`, then `C`. |
| `P` says "Nothing to plan yet" | You skipped `C`. Press `C`, then `P`. |
| `A` says "No plan yet" | Press `C`, then `P`, then `A`. |
| `A` logs `DUPLICATE … already recorded` | That repair already ran. Say so ("that's the retry safety at work") or press `R` and start again. |
| `A` logs `REJECTED … stale` | The order moved since the plan. Press `C`, `P`, `A`. |
| Terminal empty, but the panels move | Keep going. Say: "the panels are the proof." |

Anything bigger: [`FACILITATOR-GUIDE.md`](FACILITATOR-GUIDE.md), section 6.
