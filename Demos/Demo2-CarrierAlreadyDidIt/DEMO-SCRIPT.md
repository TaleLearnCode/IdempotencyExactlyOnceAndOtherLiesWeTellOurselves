# Demo 2 — The Carrier Already Did It: stage script

**Slot:** 22:00–25:30 (planned 3:30, hard stop 4:00) · **Slide before:** 17, "Let's make the outcome unknowable." · **Slide after:** 18, "The second lie."
**Landing line:** *Retries need identity.*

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

1. Move the Demo 2 tab (`http://localhost:7102`) into its **own window**. Full screen (F11). Zoom to your rehearsed level. Pick the theme.
2. Press **`R`** (Reset order).
3. Confirm all of this on screen:
   - Status pills are green: **Carrier API · Live feed**.
   - **0 labels** at the carrier.
   - The attempts list says **No requests yet**.
   - The wait meter says **Northstar is idle**.
   - **Naive retry** is greyed out.
4. Press **`L`** so the terminal is empty.
5. Alt+Tab back to the slides. Do not touch the demo again until slide 17.

If anything differs, stop and open the facilitator guide, section 6.

---

## Step 1 — Slide 17, "Let's make the outcome unknowable" (21:45–22:00)

**DO** Slide 17 is on screen. Speak.

**SAY**

> Let's reproduce that one too.
> The carrier will commit the label...
> and then wait longer than Northstar is willing to wait for the response.

**DO** On the last sentence, Alt+Tab to the browser. Don't click anything.

---

## Step 2 — Tour of the screen (22:00–22:15)

**SHOW** The demo is idle. Point at each part as you name it.

| Where | What it is |
| --- | --- |
| **Top right** | Status pills and the theme toggle. |
| **Under the title** | The buttons: **Reset order**, **Send ship request**, **Naive retry**, **Send clean**. |
| **Centre** | A sequence diagram with two lanes: **Northstar** and the **Carrier**. Arrows and notes will appear on it. Above it, the **wait meter**: how long Northstar has been waiting, out of 5 seconds. |
| **Right** | The **labels** card: how many shipping labels the carrier actually holds (**0**). Below it, the list of Northstar's request attempts. |
| **Bottom** | The terminal: live log lines from both Northstar and the carrier. |

**SAY**

> On the left is Northstar's shipping service.
> On the right is the carrier.
> The big number is the truth: how many labels the carrier actually holds.
> Right now: zero.
> Northstar will wait five seconds for an answer.

---

## Step 3 — Send the request; the carrier commits and stalls (22:15–23:15)

**SAY**

> Northstar sends the request.

**DO** Press **`S`** (Send ship request).

**SHOW** Roughly 5 seconds, in this order:

1. Terminal: `$ ship --fault CommitThenDelay`, `REQUEST #1 POST /labels …`. A blue arrow from Northstar to the Carrier. The **wait meter** starts filling.
2. Terminal: `RECEIVED …`, `COMMITTED label L-901 created …` (amber). A green note on the Carrier lane: **creates L-901**. The labels counter becomes **1**, with a green chip **L-901**.
3. Terminal: `STALLING L-901 is committed, but the response is held back …` (red). A dashed amber arrow from the Carrier back toward Northstar: *201 Created L-901 · held back*.
4. Terminal: `TIMEOUT #1 no response after 5000 ms. Did it work? We cannot tell.` (red). The meter turns red. The dashed arrow turns red with a **✕**. A red note on Northstar: **TIMEOUT · outcome unknown**.

**SAY** (while the meter fills)

> Watch the carrier side.
> Label L-901 is created.
> The carrier has committed the effect.
> But Northstar is still waiting.
> And...

**DO** Wait until the meter turns red.

**SAY**

> **timeout.**

**DO** Point at the green *creates L-901* note, then at the red TIMEOUT note. The effect happened; Northstar can't see it.

---

## Step 4 — The naive retry (23:15–24:15)

**SHOW** The cue line reads *A timeout does not mean failure. It means: I don't know.* **Naive retry** is now enabled.

**SAY**

> A timeout isn't a failure.
> A timeout means: I don't know.
> But our naïve retry logic says:
> "That failed. Try again."

**DO** Press **`T`** (Naive retry).

**SHOW**

1. Terminal: `$ retry`, `RETRY the request failed, so try again (backoff 1000 ms)` (amber). An amber note on Northstar.
2. Terminal: `REQUEST #2 POST /labels …`. An amber arrow to the Carrier. The meter restarts.
3. Terminal: `COMMITTED label L-902 created …`. A red note on the Carrier lane: **creates L-902**. The counter becomes a red **2** with chips **L-901** and **L-902**.
4. Terminal: `RESPONSE #2 201 Created label=L-902 …` (green). A green arrow back to Northstar. The meter turns green.
5. The page settles: the labels card gets a red border and *One order. Two labels.* The attempts list shows **#1 Timed out after 5.0 s** and **#2 201 Created L-902**. A debrief card appears.

**SAY**

> New request.
> Carrier accepts it.
> And now we have **L-902.**

**DO** Stop talking for three seconds. Point at the red **2** and the two chips.

*(About 10 seconds after the first request, the terminal may add `RESPONSE LOST the client had already given up; the 201 for L-901 went nowhere`. If it appears now, point at it: "and there is the carrier answering a client that's long gone.")*

---

## Step 5 — Debrief (24:15–25:30)

**DO** Stay on the red screen, or Alt+Tab to the slides and advance to **slide 18, "The second lie."** Leave the demo as it is.

**SAY**

> The first request didn't fail.
> **Our observation of the first request failed.**
> That's a very different problem.
> And now Riley has learned something else:
> Retries need more than backoff.
> **Retries need identity.**

**Don't:** reset, add an idempotency key, or run the clean case. Demo 3 shows the fix; Demo 4 repairs this mess.

---

## Optional: the clean control run (only if asked, or you have 30 seconds spare)

**DO** Press **`R`**, then **`C`** (Send clean).

**SHOW** One request, one answer in a few milliseconds, one label, green. No timeout.

**SAY**

> Same code, same carrier. No stall.
> It looks perfectly correct.
> The retry logic is fine, right up until an answer goes missing.

**DO** Press **`R`** again. Alt+Tab back to the slides.

---

## If something goes wrong

Never debug in front of the audience for more than 20 seconds. Quick fixes:

| You see | Do |
| --- | --- |
| Nothing happens after `S` | Check the **Carrier API** pill. Green: wait 5 seconds, press `R`, then `S`. Say: "Let me reset and run that again." |
| Answered in milliseconds, no timeout | Wrong button, or the stall already fired. Press `R`, then `S` (not `C`). |
| **Naive retry** greyed out | Wait for the red meter. If it never comes: `R`, `S`. |
| A second label already exists before `T` | Press `R`, then `S`. Say: "Let me start that clean." |
| The terminal is empty, but the diagram moves | Keep going. Say: "the counter is the proof." |

Anything bigger: [`FACILITATOR-GUIDE.md`](FACILITATOR-GUIDE.md), section 6.
