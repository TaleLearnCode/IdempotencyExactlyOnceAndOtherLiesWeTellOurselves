# Demo 1 — The Message Came Back: stage script

**Slot:** 12:00–16:30 (planned 4:30, hard stop 5:00) · **Slide before:** 11, "Let's break it." · **Slide after:** 12, "Nothing malfunctioned."
**Landing line:** *One logical order. Two business effects.*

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

1. Move the Demo 1 tab (`http://localhost:7201`) into its **own window**. Full screen (F11). Zoom to your rehearsed level. Pick the theme.
2. Press **`R`** (Reset order).
3. Confirm all of this on screen:
   - Four status pills are green: **Service Bus · Cosmos DB · Function host · Live feed**.
   - **Reserved 0**, with "of 1 requested" underneath.
   - The attempts list says **No deliveries yet**.
   - The cue line under the buttons says *Order ready.*
4. Press **`L`** so the terminal is empty.
5. Alt+Tab back to the slides. Do not touch the demo again until slide 11.

If any pill is red, or the numbers are different, stop and open the facilitator guide, section 6.

---

## Step 1 — Slide 11, "Let's break it" (11:30–12:00)

**DO:** Slide 11 is on screen. Speak.

**SAY**

> Rather than trust the diagram, let's make Riley reproduce the incident.
> We're going to let the inventory write commit...
> and then deliberately fail before successful message settlement.

**DO** On the last sentence, Alt+Tab to the browser. Don't click anything.

---

## Step 2 — Tour of the screen (12:00–12:30)

**SHOW:** The demo is idle. Point at each part as you name it.

| Where | What it is |
| --- | --- |
| **Top right** | Status pills (all green) and the theme toggle. |
| **Under the title** | The buttons: **Reset order**, **Send message + inject failure**, **Send clean**. |
| **Centre** | The flow diagram: **Operator → Service Bus → Function → Cosmos DB**. A queue with empty slots. A `Complete()` path from the Function back to Service Bus. A delivery badge that will say `deliveryCount`. |
| **Right** | The big **Reserved** counter (**0**, "of 1 requested"), and the list of delivery attempts (empty). |
| **Bottom** | The terminal: the real log lines from the Function, live. Empty. |

**SAY**

> Here's our synthetic Northstar order.
> One unit requested.
> Nothing reserved.
> First delivery.
> On the left, a message goes from the operator into Service Bus.
> A Function picks it up, and reserves inventory in Cosmos DB.
> When that works, the Function tells Service Bus: complete.
> And I've enabled one prebuilt failure condition:
> **fail after the durable state change.**

**DO** Point at **Reserved 0 of 1**, then at the red **Send message + inject failure** button. Don't explain the architecture; slide 10 already did.

---

## Step 3 — Send the message and let it commit (12:30–14:00)

**DO** Press **`S`** (Send message + inject failure). Then stop moving the mouse.

**SHOW:** About 5 seconds of animation. Each step is half a second or so apart:

1. Terminal: `$ send --fault PostCommitAbandon`, then `SENT …`. An envelope travels from the Operator into Service Bus. One queue slot fills.
2. Terminal: `RECEIVED … deliveryCount=1 …`. The envelope moves into the Function. The badge reads **deliveryCount 1**.
3. Terminal: `COMMITTED … reserved=1` (amber). The envelope moves to Cosmos DB, which pulses. The counter becomes **1**.
4. Terminal: `INJECTED PostCommitAbandon: abandoning the message after the commit …` (red). The Function turns red. A **red X** appears on the `Complete()` path.

**SAY** (fit these to the animation; don't read the log)

> The Function receives the message.
> Inventory becomes one.
> Cosmos says the write is committed.
> And now we inject the failure.

**DO** Pause two full seconds on the red X.

**SAY**

> Notice what we **don't** have:
> **successful settlement.**

**DO** Point at the X on the `Complete()` path.

---

## Step 4 — Say nothing; let it come back (14:00–15:15)

**SHOW:** Redelivery starts by itself within a few seconds. Don't press anything.

1. The envelope travels back from the Function to Service Bus along a red dashed path (*redelivering…*).
2. Terminal: `RECEIVED … deliveryCount=2 invocation=<different>`. The badge turns red: **deliveryCount 2**.
3. Terminal: `COMMITTED … reserved=2` (amber). The counter turns red: **2**.
4. Terminal: `SETTLED … message completed` (green). A green tick on `Complete()`.
5. The page settles: the Reserved card gets a red border and the line *One logical order. Two business effects.* The attempts list shows two rows with **different invocation IDs**. A debrief card appears.

**DO** **Say nothing** until the counter has turned red (about 4 seconds).

**SAY**

> Service Bus eventually gives us the message again.
> Different invocation.
> Delivery count has increased.
> But our naive handler performs the same relative update again.
> And now:
> **Reserved quantity: two.**
> One logical order.
> **Two business effects.**

**DO** Stop talking for three seconds. Point at the red **2**. Then at the two rows in the attempts list (*deliveryCount 1* and *deliveryCount 2*, different invocation IDs).

---

## Step 5 — Debrief on slide 12 (15:15–16:30)

**DO** Alt+Tab to the slides. Advance to **slide 12, "Nothing malfunctioned."** Leave the demo exactly as it is.

**SAY**

> Here's the important part.
> Service Bus didn't fail.
> Azure Functions didn't fail in some surprising undocumented way.
> Cosmos didn't fail.
> Every component did something reasonable within its own boundary.
> **Our composition was wrong.**

Then continue with slide 12 as written in the speaker script.

**Don't:** reset, fix anything, or run the clean case. Demo 3 replays these same failures against the hardened design.

---

## Optional: the clean control run (only if asked, or you have 30 seconds spare)

**DO** Alt+Tab to the browser. Press **`R`**, then **`C`** (Send clean).

**SHOW** One delivery. **Reserved 1**, green. No red X. No debrief card.

**SAY**

> Same code. Same message. No failure.
> It looks perfectly correct.
> The handler "works" until the world gets messy.

**DO** Press **`R`** again, then Alt+Tab back to the slides.

---

## If something goes wrong

Never debug in front of the audience for more than 20 seconds. Quick fixes:

| You see | Do |
| --- | --- |
| Nothing happens after `S` | Wait 5 seconds. Press `R`, then `S`. Say: "Let me reset and run that again." |
| Counter is already 1 or 2 before you press `S` | Press `R`, then `S`. Say: "Let me start that clean." |
| It goes green at 1 with no red X | Wrong button. Press `R`, then `S` (not `C`). |
| No redelivery after 5 seconds | Keep talking about the red X ("settlement never happened; the broker is waiting"). If still nothing at 3:30, go to the facilitator guide, section 6. |
| Terminal empty but the counter moves | Keep going. Say: "the counter is the proof." |

Anything bigger: [`FACILITATOR-GUIDE.md`](FACILITATOR-GUIDE.md), section 6.
