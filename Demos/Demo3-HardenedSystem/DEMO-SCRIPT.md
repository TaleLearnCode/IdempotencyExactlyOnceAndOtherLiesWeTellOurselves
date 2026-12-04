# Demo 3 — The Hardened System: stage script

**Slot:** 36:15–43:30 (planned 7:15, hard stop 8:00) · **Slide before:** 26, "Break it again." · **Slide after:** 27, "Duplicates still happened."
**Landing line:** *Duplicate business state: zero.*
**Final scoreboard:** Reserved 1 · Labels 1 · Order version 4 · Duplicates absorbed 2 · Stale rejected 1 · Corruption 0.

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

1. Move the Demo 3 tab (`http://localhost:7303`) into its **own window**. Full screen (F11). Zoom to your rehearsed level. Pick the theme.
2. Press **`R`** (Reset order).
3. Confirm all of this on screen:
   - Five status pills are green: **Service Bus · Cosmos DB · Function host · Carrier API · Live feed**.
   - Scoreboard: **Reserved 0 · Labels 0 · Order version 3**. Duplicates, Stale, and Corruption show **0** (or a dash).
   - Inbox and Outbox lists both say **Empty**.
   - The Carrier node says **no labels**.
   - The cue line under the buttons says the order is ready at version 3.
4. Press **`L`** so the terminal is empty.
5. Alt+Tab back to the slides. Do not touch the demo again until slide 26.

If anything differs, stop and open the facilitator guide, section 6.

---

## Step 1 — Slide 26, "Break it again" (35:45–36:15)

**DO** Slide 26 is on screen. Speak.

**SAY**

> So let's be unfair to the new architecture.
> We're going to give it the same failures.
> Then we're going to send the same logical operation twice.
> Then we're going to send it stale work.
> The goal isn't to make duplicates disappear.
> Watch what happens to the **business state**.

**DO** On the last sentence, Alt+Tab to the browser. Don't click anything.

---

## Step 2 — Tour of the screen (36:15–36:45)

**SHOW** The demo is idle. Point at each part as you name it.

| Where | What it is |
| --- | --- |
| **Top right** | Five status pills and the theme toggle. |
| **Under the title** | Five buttons: **Reset order**, **A · Redeliver it**, **B · Send it twice**, **C · Send old state**, **D · Replay carrier call**. |
| **Centre** | The flow: **Operator → Service Bus → Function → Cosmos DB → Carrier**. The Cosmos DB part is a **dashed box** labeled *one partition, one atomic commit*. Inside it are four chips: **Order**, **Inbox**, **Audit**, **Outbox**. |
| **Right, top** | The scoreboard, *Business state*: **Reserved**, **Labels**, **Order version**, **Duplicates absorbed**, **Stale rejected**, **Corruption**. |
| **Right, below** | The **Inbox** and **Outbox** record lists. |
| **Bottom** | The terminal: live log lines from the Function, the relay, and the carrier. |

**SAY**

> Same story, same order.
> But now the Function doesn't just do the work and hope.
> It makes one decision, inside this dashed box:
> the order, an inbox record, an audit entry, and an outbox record,
> all committed together, or not at all.
> The carrier sits outside the box.
> Over here is the scoreboard: the business state.
> Reserved zero. Labels zero. The order is at version three.

**DO** Point at the dashed box, then at the carrier, then at the scoreboard.

---

## Step 3 — Experiment A: redelivery (36:45–38:00)

**SAY**

> First, the exact failure from Demo 1.

**DO** Press **`A`** (Redeliver it).

**SHOW:** About 8 seconds, in this order:

1. Terminal: `$ send --experiment A …`, `SENT ShipOrder op=Ship:NS-10482:v3 expectedVersion=3 … fault=PostCommitAbandon`. An envelope goes from Operator → Service Bus. A line above the diagram shows the `operationId`, `expectedVersion`, and `messageId`.
2. Terminal: `RECEIVED … deliveryCount=1 …`. The envelope reaches the Function. Badge: **deliveryCount 1**.
3. Terminal: `ACCEPTED … inbox=ACCEPTED order v3 -> v4 outbox=CREATED reserved=1 (one atomic commit)` (amber). The envelope enters the dashed box. The box pulses **green**. The chips **Order, Inbox, Outbox, Audit** light up one after another. Banner: **ACCEPTED · order v3 → v4 · one atomic commit**. Scoreboard: **Reserved 1 · Version 4**.
4. Terminal: `INJECTED PostCommitAbandon: abandoning the message after the commit …` (red). The Function turns red with a **✕**. The envelope loops back to Service Bus.
5. Terminal: `RECEIVED … deliveryCount=2 invocation=<new> …`. Badge turns red: **deliveryCount 2**.
6. Terminal: `DUPLICATE … already in the inbox. No business mutation.` The envelope enters the box. The box turns **blue**. The **Inbox** chip highlights; the **Order** chip stays still. Banner: **DUPLICATE · already in the inbox · no business mutation**. Scoreboard: **Duplicates 1**, Reserved still **1**.
7. Terminal: `SETTLED … message completed` (green).

Somewhere in steps 3–7, the outbox relay runs by itself: `RELAY publishing outbox …`, the carrier's `CREATED label L-901`, then `RELAY outbox … marked Published`. An envelope travels from the Outbox chip to the Carrier. Scoreboard: **Labels 1**. You don't need to mention it yet.

**SAY** (during steps 1–3; stop when the box turns green)

> First attempt.
> Operation ID is accepted.
> Inbox record created.
> Order moves from version three to version four.
> Outbox record created.
> Atomic commit.

**DO** Point at the four chips lighting up together inside the dashed box.

**SAY** (when the Function turns red)

> Now we deliberately create the same settlement problem.
> Service Bus redelivers.
> New invocation.
> Same operation ID.
> And this time:
> **Duplicate.**
> No second business mutation.

**DO** Pause two seconds on the blue DUPLICATE banner. Point at **Reserved 1** and **Order version 4**: the same numbers as before the redelivery. In Demo 1, this was a red 2.

---

## Step 4 — Experiment B: different MessageId, same OperationId (38:00–40:00)

**SAY**

> Now let's make it harder.

**DO** Press **`B`** (Send it twice).

**SHOW**

1. Terminal: `SENT … op=Ship:NS-10482:v3 … messageId=<different>`. The line above the diagram shows the **same operationId** and a **new messageId**.
2. Terminal: `RECEIVED … deliveryCount=1 …`. A first delivery of a different message.
3. Terminal: `DUPLICATE … already in the inbox …`. Blue box, Inbox chip lit, banner **DUPLICATE**. Scoreboard: **Duplicates absorbed 2**. **Reserved 1, Labels 1, Version 4**, unchanged.
4. Terminal: `SETTLED …`.

**SAY**

> This isn't even the same transport message.
> Different Message ID.
> Same logical operation.
> Broker-level identity says these are different.
> Business-level identity says they're the same.
> **The inbox wins.**
> Still one reservation.
> Still one downstream intention.

**DO** Point at the line above the diagram (two different message IDs, one operation ID). Then at **Labels 1**.

---

## Step 5 — Experiment C: stale command (40:00–41:30)

*(First thing to cut if you are past 5:30. Skip to Step 6.)*

**SAY**

> Now here's an old command.

**DO** Press **`C`** (Send old state).

**SHOW**

1. Terminal: `SENT … op=Ship:NS-10482:v2 expectedVersion=2 …`. A new operation ID, **expectedVersion 2**.
2. Terminal: `RECEIVED …`.
3. Terminal: `REJECTED_STALE … expectedVersion=2 actualVersion=4. Stale transition refused.` (amber). The box turns **amber**. The Order and Inbox chips go amber. Banner: **REJECTED_STALE · expected v2, order is v4**. Scoreboard: **Stale rejected 1**; everything else unchanged.
4. Terminal: `SETTLED …`.

**SAY**

> It believes the order is version two.
> The order is actually version four.
> We don't blindly apply it.
> We reject the stale transition.
> That's not duplicate detection.
> **That's state-machine correctness.**

---

## Step 6 — Experiment D: the carrier (41:30–42:30)

**SAY**

> Now the other side of the boundary. The carrier.

**DO** Press **`D`** (Replay carrier call). This sends the carrier the same call a relay retry would send: the same `Idempotency-Key`, `Ship:NS-10482:v3`.

**SHOW**

1. Terminal: `$ replay-carrier --key Ship:NS-10482:v3`.
2. Carrier lines: `RECEIVED POST /labels … Idempotency-Key=Ship:NS-10482:v3`, then `REPLAYED same Idempotency-Key …: returning the ORIGINAL label L-901. No second label.` (green). The Carrier lights up. Banner: **CARRIER · same key → original L-901 · no second label**. Scoreboard: **Labels** stays **1**.
3. Terminal: `REPLAY carrier answered 200: label L-901, replayed=true`.

**SAY**

> And when the carrier sees the same operation again,
> it doesn't create another label.
> It returns the result associated with the original idempotency key.
> **Same intention.**
> **Same effect.**

---

## Step 7 — Debrief at the scoreboard (42:30–43:30)

**SHOW** The **debrief card** appears: three green checks and *Corruption didn't happen.* The **Corruption** tile is green with **0**. Scoreboard: **Reserved 1 · Labels 1 · Order version 4 · Duplicates absorbed 2 · Stale rejected 1 · Corruption 0**.

**DO** Point at the scoreboard. Read it slowly.

**SAY**

> Look at the dashboard.
> We absolutely had duplicates.
> We had retries.
> We had redelivery.
> We had stale work.
> What we don't have...
> **is duplicate business state.**

**DO** Alt+Tab to the slides. Advance to **slide 27, "Duplicates still happened."** Leave the demo as it is.

**Don't:** reset, change anything, or explain the code.

---

## If something goes wrong

Never debug in front of the audience for more than 20 seconds. Quick fixes:

| You see | Do |
| --- | --- |
| Nothing happens after `A` | Check the pills. All green: wait 5 seconds, press `R`, then `A`. Say: "Let me reset and run that again." |
| `A` shows DUPLICATE straight away | Leftover state. Press `R`, then `A`. Say: "Let me start that clean." |
| No redelivery after about 5 seconds | Keep talking over the red ✕ ("settlement never happened; the broker is waiting"). At 5:30 elapsed, skip to Step 6 or Step 7. |
| Labels stays 0 after `A` | Wait a second (the relay polls every half second). Check the **Carrier API** pill. |
| `B` shows ACCEPTED | `A` didn't run since the last reset. Press `R`, `A`, `B`. |
| `D` says "No outbox record yet" | Skip `D` and go to Step 7; read the scoreboard aloud. |
| Debrief card never appears | It needs A, B, C **and** D. Read the scoreboard aloud instead. |
| Terminal empty but the scoreboard moves | Keep going. Say: "The scoreboard is the proof." |

If you are running long, **cut Step 5 (experiment C)**; the concept is on slide 25.

Anything bigger: [`FACILITATOR-GUIDE.md`](FACILITATOR-GUIDE.md), section 6.
