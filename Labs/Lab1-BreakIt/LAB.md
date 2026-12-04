# Lab 1: Break it

**About 7 minutes in the live session; allow 15 to 20 on your own. No code to write.** You run a perfectly reasonable order service, make it fail at the worst possible moment, and watch one order get reserved twice and shipped twice.

**Pass:** `.\Check-Lab.ps1 -Lab 1` sees both failures on screen, and you answer one question: *which step was not idempotent?*

## The story

Riley Morgan orders one replacement part from Northstar Parts. The order is **NS-10482**: one unit. In the real incident, Northstar's systems reserved two units and created two shipping labels for it. Nothing crashed, no component was broken, and every service did exactly what its documentation says. In this lab you reproduce that on your own machine, so you can see *why* it happens. The next three labs fix it.

## What you are running

```text
 you (web client)          Azure Service Bus           Azure Function              Cosmos DB          Shipping carrier
 press a button   ──────►  queue lab-ship-commands ──► ShipOrderFunction  ──────►  the order   and ──► mock carrier API
 "send the order"          (holds the message)         1. reserve stock            Reserved += 1        POST /labels
                                                       2. ask for a label                               (makes a label)
                                                       3. settle the message
```

Everything runs on your laptop: the Service Bus and Cosmos DB emulators in Docker, plus the three small programs that `Start-Lab.ps1` opens in their own windows. The Function (`ShipOrderFunction`) is the order service. For one order message it does three things, in this order:

1. **Reserves stock** in Cosmos DB: `Reserved += 1`.
2. **Asks the carrier for a shipping label**: `POST /labels`, waiting at most 5 seconds for the answer.
3. **Settles the message** with Service Bus: *complete* it if everything worked (Service Bus deletes it), or *abandon* it if the carrier call failed (Service Bus puts it back on the queue and delivers it again).

Each step is reasonable on its own. The lab is about what happens when the same message gets handled twice.

### Words you will see

| Word | Meaning |
| --- | --- |
| **Message** | One "please ship order NS-10482" request sitting on the queue |
| **Delivery / delivery count** | Each time Service Bus hands the message to the Function. First time is delivery 1; a retry is delivery 2 |
| **Abandon** | The Function tells Service Bus "I did not finish this one, give it to me again" |
| **At-least-once delivery** | Service Bus's promise: a message is never silently lost, and in exchange it may arrive more than once |
| **Idempotent** | Safe to repeat: doing it twice has the same result as doing it once |

## 1. Start the app (about 2 minutes)

From the `Labs` folder, in PowerShell 7:

```powershell
.\Start-Emulators.ps1      # skip if the emulators are already running
.\Start-Lab.ps1 -Lab 1
```

Three windows open (mock carrier, web client, Function host) and your browser shows <http://localhost:7403>. **Leave the three windows open**; closing one stops that part of the system. Wait until all four status pills at the top right (Service Bus, Cosmos DB, Function host, Carrier) are **green**. The Function host window takes the longest: it is ready when it lists `ShipOrder`.

### How to read the screen

| Part of the screen | What it shows | Why you care |
| --- | --- | --- |
| **Buttons** (top) | Each one plays a part in the story. The letter on a button is its keyboard shortcut | This is how you drive the system |
| **Order in Cosmos DB** | The order as it is *really stored*: `Requested` (what the customer asked for), `Reserved` (what the system actually set aside), and one row per delivery the Function handled | The truth about your own data. `Reserved` should never be bigger than `Requested` |
| **Labels at the carrier** | Every shipping label the carrier created for this order. Each label is a parcel that will ship | The truth about the outside world, which your database cannot undo |
| **Live log** | What you, the Function and the carrier did, in time order | Tells you *why* the panels changed |

What the buttons do:

| Button | Sends | Plays the part of |
| --- | --- | --- |
| **R Reset** | nothing: puts the order back to `Requested 1, Reserved 0`, removes all labels, restarts label numbers at L-901 | a clean slate. **Press it before every scenario** |
| **1 Send order (clean)** | one order message, no tricks | an ordinary day |
| **2 Send + abandon after reserve** | the same message, marked "abandon me once, right after the stock is reserved" | a Function that crashes, is redeployed, or loses its lock *after* writing to the database |
| **3 Send + carrier stalls** | the same message, marked "tell the carrier to create the label and then answer 10 seconds late" | a carrier that is slow at the worst moment |

## 2. The healthy baseline (1 minute)

**Do:** press **R**, then **1 Send order (clean)**.

**What happens:** one message goes onto the queue. The Function receives it (delivery 1), reserves one unit, asks the carrier for a label, gets **L-901**, and completes the message.

**You should see:**

- Order panel: `Requested 1`, `Reserved 1` (in green), and one row `1 | 1 | … | Reserved; label L-901; completed`.
- Labels panel: one label, **L-901**.
- Live log (shortened): `RECEIVED deliveryCount=1` → `COMMITTED reserved=1` → `CARRIER POST /labels` → `COMMITTED label L-901` → `CARRIER 201 Created label=L-901` → `SETTLED message completed`.

**What this tells you:** when nothing goes wrong, the naive handler looks perfectly correct. Its tests would pass. Everything after this only happens when something fails at the wrong moment, which is why distributed systems bugs survive code review.

**If your screen differs:** `Reserved` stays 0 and nothing appears in the log? The Function host is not ready yet; wait until its window lists `ShipOrder`, press **R**, and try again.

## 3. The message came back (3 minutes)

**Do:** press **R**, then **2 Send + abandon after reserve**. Wait about 10 seconds.

**What happens, step by step:**

1. The Function receives the message (delivery 1) and reserves one unit. **That write to Cosmos DB is committed.**
2. Before it tells Service Bus the work is done, it *abandons* the message instead. In real life this is a crash, a deployment, a network blip, or a lock that expired right after the database write.
3. Service Bus has no way to see inside Cosmos DB. All it knows is that the message was never completed. So it does exactly what it promised: it delivers the message again (delivery 2).
4. The Function has no memory of delivery 1. It treats the message as brand new and reserves again.
5. This time it finishes: gets a label and completes the message. (The fault fires only once, so delivery 2 succeeds.)

**You should see:**

- Order panel: `Requested 1`, **`Reserved 2`** (in red), and a red banner: *"Reserved 2 for a request of 1: one logical order, 2 business effects."*
- Two attempt rows: delivery 1 `Reserved; settlement withheld`, delivery 2 `Reserved; label L-901; completed`.
- Live log (shortened): `RECEIVED deliveryCount=1` → `COMMITTED reserved=1` → `INJECTED PostCommitAbandon` → `RECEIVED deliveryCount=2` → `COMMITTED reserved=2` → … → `SETTLED`.
- Labels panel: **one** label, L-901. The carrier was only asked during delivery 2, because delivery 1 abandoned before reaching that step.

**The problem, and why:** one customer order now holds **two** units of stock. Service Bus did not misbehave: it promises *at-least-once* delivery, so a message may arrive more than once. The bug is in our handler. `Reserved += 1` is not safe to repeat, and nothing records that this message (or this order operation) was already handled. The first reservation was real and committed; the retry added a second.

Think about it before moving on: **which step of the handler was not idempotent?** (You will be asked.)

## 4. The carrier already did it (4 minutes)

**Do:** press **R**, then **3 Send + carrier stalls**. Wait about **15 seconds**, until the last log line says `RESPONSE LOST`.

**What happens, step by step:**

1. The Function reserves one unit and asks the carrier for a label.
2. The carrier creates **L-901**. The parcel now exists. Then it *holds back its answer for 10 seconds*.
3. The Function only waits 5 seconds. From where it sits, the call just timed out. It cannot tell "the carrier failed" from "the carrier succeeded but the answer is late", so it treats silence as failure and abandons the message.
4. Service Bus delivers the message again. The Function reserves again, then asks the carrier again with a **brand-new request**.
5. The carrier has no way to recognise a repeat, so it creates a second label, **L-902**.
6. Five seconds later the carrier finally sends the answer for L-901, but nobody is listening any more.

**You should see:**

- Order panel: `Reserved 2` (red) and the banner, with rows `Reserved; carrier call failed; abandoned` and `Reserved; label L-902; completed`.
- Labels panel: **two labels, L-901 and L-902**, a red banner *"One order, 2 labels: the carrier shipped it 2 times,"* and a different `request` value on each label: the carrier saw two unrelated requests.
- Live log (shortened): `CARRIER POST /labels request=…` → carrier `COMMITTED label L-901` → carrier `STALLING` → `CARRIER failed: no response after 5000 ms (did it work? we cannot tell)` → `RECEIVED deliveryCount=2` → `COMMITTED reserved=2` → carrier `COMMITTED label L-902` → … → carrier `RESPONSE LOST`.

**The problem, and why:** a timeout is an **unknown outcome**, not a failure. The effect (a label, a parcel) may already have happened in a system you do not control, and retrying with nothing the other side can recognise turns one shipment into two. This one is worse than the stock: an extra reservation is a number in your own database that you can correct; an extra parcel is out in the world.

## 5. Check your work (2 minutes)

Run this **straight away, without pressing any button first** (pressing R would wipe what you just produced):

```powershell
.\Check-Lab.ps1 -Lab 1
```

It reads what is on screen: is `Reserved` bigger than `Requested`, and are there two labels? Then it asks one question. Answer in one line, for example *"the stock reservation and the carrier call"*.

**Stop and think first.** In both scenarios something ran a second time and did its work again. Which steps?

> **Answer.** Both. `Reserved += 1` ran again on the redelivery, because nothing recorded that this message (or this operation) was already handled. The carrier call ran again with a new request ID, so the carrier could not tell it was a repeat and created a second parcel.
>
> Service Bus kept its promise: *at-least-once* delivery. A timeout is an **unknown outcome**, not a failure. The extra reservation can be corrected after the fact. The extra parcel is already out in the world.

**If the check says FAIL:** it names what it did not see. `Reserved 0` or `0 labels` means the screen was reset after the scenario: press **3** again, wait for `RESPONSE LOST`, and run the check immediately.

## What the next labs fix

| What you just saw | Fixed in | How |
| --- | --- | --- |
| A redelivery reserves stock again | [Lab 2](../Lab2-Identity/LAB.md) | Give each operation an identity: an inbox that remembers it, an expected order version, and one atomic write |
| A retry creates a second label | [Lab 3](../Lab3-Outbox/LAB.md) | An outbox, and an `Idempotency-Key` the carrier recognises |
| Damage that already happened | [Lab 4](../Lab4-Reconcile/LAB.md) | Reconcile, then apply a guarded, recorded repair |

Stuck? `.\Get-Hint.ps1 -Lab 1`. You do not need to close anything before Lab 2: `Start-Lab.ps1` replaces the running app.
