# Demo 1 — The Message Came Back

Part of the demos for the talk ***Idempotency, Exactly-Once, and Other Lies We Tell Ourselves***.

**The question this demo answers:** *What happens when a state change commits but the message that caused it is never settled?*

**Short answer:** the broker delivers the message again, the handler does the same work again, and one logical order produces two business effects. Nothing malfunctioned. The composition was wrong.

---

## The story

Riley Morgan works on order fulfillment at a fictional company, Northstar Parts. Order `NS-10482` asks for **one** unit of inventory. A message goes through Azure Service Bus to an Azure Function, which reserves the inventory in Cosmos DB and then tells Service Bus it is finished (*completes* the message).

This demo makes one thing go wrong in a very ordinary place: **after** the reservation is committed, and **before** the message is completed. Then it shows what happens next.

## What you will see

When you press the failure button, you will see the following, in order:

1. The message is delivered to the Function (`deliveryCount = 1`).
2. The Function reserves one unit in Cosmos DB. The reservation is committed. **Reserved = 1.**
3. The failure fires: the Function never completes the message.
4. Service Bus, which never heard that the message was handled, delivers it again (`deliveryCount = 2`, a different Function invocation).
5. The handler does the same thing again. **Reserved = 2** for an order that asked for **1**.

The page shows this as an animated diagram, a big **Reserved** counter, a list of delivery attempts, and a live terminal with the real log lines.

## Run it yourself

### Prerequisites

Docker Desktop, the .NET 10 SDK, Azure Functions Core Tools v4, and PowerShell. Full details, including how the Service Bus and Cosmos DB emulators are installed, are in [`../EMULATORS.md`](../EMULATORS.md).

### Start

From the `Demos` folder:

```powershell
.\Start-Emulators.ps1                      # once: Service Bus, Cosmos DB and storage emulators
.\Demo1-MessageCameBack\Start-Demo.ps1     # build, reset the order, start the Function host and web client
```

Your browser opens at **http://localhost:7201**. Wait until the status pills at the top are all green.

(`.\Start-AllDemos.ps1` starts every demo at once; each uses its own ports, queue, and database.)

### Walk through it

1. Press **Reset order** (`R`). The order is Requested 1, Reserved 0.
2. Press **Send message + inject failure** (`S`). Watch the diagram and the terminal. After a few seconds, the counter turns red and shows **2**.
3. Look at the **attempts list**: two deliveries, different invocation IDs, same message.
4. Press **Reset order**, then **Send clean** (`C`). The same code with no failure: one delivery, Reserved 1, green. It looks correct, which is the problem.

Keyboard: `R` reset, `S` send with failure, `C` send clean, `L` clear the terminal.

## How it works

```mermaid
sequenceDiagram
    participant Op as Operator (web page)
    participant SB as Service Bus queue
    participant Fn as Function (naive handler)
    participant DB as Cosmos DB
    Op->>SB: ReserveCommand(order NS-10482, qty 1) + demo.fault
    SB->>Fn: deliver (deliveryCount 1, Peek-Lock)
    Fn->>DB: Reserved += 1 (commits, Reserved = 1)
    Fn--xSB: Abandon (instead of Complete) - the injected failure
    SB->>Fn: deliver again (deliveryCount 2, new invocation)
    Fn->>DB: Reserved += 1 (commits, Reserved = 2)
    Fn->>SB: Complete
```

### The naive handler

[`src/Demo1.Functions/NaiveReserveFunction.cs`](src/Demo1.Functions/NaiveReserveFunction.cs) is the heart of the demo. It is deliberately the handler most teams ship:

- It receives the message using **Peek-Lock**: the broker keeps the message until the handler settles it.
- It does a **relative update**: `order.Reserved += command.Quantity`. There is no operation identity, no record of what it has already done, and no version check.
- It commits to Cosmos DB, and only then settles the message.

If the message is not settled (a crash, a lost lock, a dropped connection, or an explicit abandon), Service Bus redelivers it. That is the contract: **at-least-once delivery**. The handler is the part that has to cope.

### How the failure is injected

The message carries an application property `demo.fault = PostCommitAbandon`. After the Cosmos DB commit, the handler **abandons** the message instead of completing it. To the broker, that looks the same as a crash or a lost lock: delivered, never settled. A note on the order document (`faultsFired`) makes the fault fire **once**, so the redelivery completes normally. No infrastructure is disrupted.

### Where the page's data comes from

- The **terminal** shows the Function's real log lines (it posts them to the web client).
- The **Reserved counter** and **attempts list** are read straight from the Cosmos DB document every 400 ms, so they show what is actually stored, not what the Function claims.

## What to look at in the code

For a guided tour of every project and file, see [`SOLUTION-GUIDE.md`](SOLUTION-GUIDE.md).

| File | What to look for |
| --- | --- |
| `src/Demo1.Functions/NaiveReserveFunction.cs` | The relative update, the commit, and the settlement that never happens. |
| `src/Demo1.Shared/Models.cs` | The `ReserveCommand`, and the order document with its list of attempts. |
| `src/Demo1.Web/OrderPoller.cs` | How the page reads the real state from Cosmos DB. |
| `src/Demo1.Web/Program.cs` | The buttons' endpoints; the failure is injected when the message is sent. |
| `src/Demo1.Console/Program.cs` | A command-line version: `reset`, `send`, `watch`, `show`. |

| Resource | Name |
| --- | --- |
| Service Bus queue | `demo1-fulfillment-naive` (Peek-Lock, lock duration 1 minute, max delivery count 10) |
| Cosmos DB | database `demo1`, container `order-workflow`, partition key `/orderId` |
| Ports | Function host `7101`, web client `7201` |

## Try it yourself

- **Fix it the wrong way.** Move `CompleteMessageAsync` before the Cosmos DB write. Run the failure again. What can go wrong now? (The work can be lost instead of repeated.)
- **Fix it the right way.** Demo 3 shows the full hardened design: a stable operation ID, an inbox, an expected-version check, and an outbox.
- **Watch the lock path.** Remove the abandon and let the lock expire. Redelivery takes about a minute instead of seconds and looks identical to the broker.
- **Use the command line.** `dotnet run --project src/Demo1.Console -- watch` prints the order state continuously.

## The takeaway

Service Bus did not fail. Azure Functions did not fail. Cosmos DB did not fail. Each did its job within its own boundary. The broker knew it delivered a message and never got a settlement; the database knew the reservation committed. **Nobody knew both**, and the handler had no way to recognize work it had already done.

Next: [Demo 2](../Demo2-CarrierAlreadyDidIt/README.md) shows the same unknown-outcome problem on a plain HTTP call.

## Troubleshooting

| Symptom | Fix |
| --- | --- |
| A status pill is red | Start the missing piece. Emulators: `..\Start-Emulators.ps1`. |
| "Entity not found" when sending | The emulator doesn't know the queue. `..\Start-Emulators.ps1 -RestartServiceBus` (see "Adding queues" in `..\EMULATORS.md`). |
| Page says "No order yet" | Press **Reset order**. |
| Reserved already 2 before you start | Press **Reset order** before every run. |
| Nothing happens after sending | Is the Function host window running and listing `NaiveReserve`? |

More: [`../EMULATORS.md`](../EMULATORS.md). Presenter material (stage script, rehearsal notes, rescue plans) is in [`FACILITATOR-GUIDE.md`](FACILITATOR-GUIDE.md) and [`DEMO-SCRIPT.md`](DEMO-SCRIPT.md).
