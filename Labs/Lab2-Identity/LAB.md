# Lab 2: Give the operation an identity

**About 12 minutes. Two files, four small edits.** In Lab 1, a redelivered message reserved stock a second time. Here you fix that: Service Bus may *deliver* a message many times, but the business *decision* for one operation is made once, recorded, and committed atomically.

**Pass:** `.\Check-Lab.ps1 -Lab 2` sends five messages for the same operation, and `Reserved` stays **1**, survives an abandon after commit, and rejects a stale command.

## The idea

In Lab 1, the handler asked, "Did I get a message?" and did the work. It never asked the question that matters: **"Have I already done this piece of business?"** To answer it, every command now carries two new facts:

- An **operation ID**, such as `Ship:NS-10482:v3`: the identity of the *business intention* ("ship order NS-10482, the version-3 shipment"). It is the same no matter how many times the message is delivered, resent, or replayed. It is **not** the same as the message ID, which is new for every send.
- The **expected version**: the version of the order the sender based its decision on (3). The order document has a `Version` counter that goes up by one with every real business change. If the order is already past the expected version, the command is out of date.

A new class, `OrderDecider`, answers one question: *can this business transition happen?*

| If | Outcome | What changes |
| --- | --- | --- |
| This operation is already in the **inbox** (a record of operations already decided) | `DUPLICATE` | nothing |
| The order is not at the expected version | `REJECTED_STALE` | nothing, but the decision is recorded |
| Otherwise | `ACCEPTED` | the order (+1 reserved, version + 1), its inbox record and an audit entry, **all in one transactional batch** |

### Words you will see

| Word | Meaning |
| --- | --- |
| **Inbox** | A record in Cosmos DB, one per operation ID, saying "I already decided this operation". Its document ID is built from the operation ID, so it can only be created once |
| **Audit** | One entry per decision, including the ones that changed nothing. It is the trail you read when something looks wrong |
| **Transactional batch** | Several Cosmos DB writes that all succeed or all fail together. They must share a *partition*: here, everything for one order lives in the partition `NS-10482` |
| **ETag** | A version stamp Cosmos DB puts on every document. A write that says "only if the ETag is still X" fails when someone else changed the document in between |
| **409 Conflict / 412 Precondition Failed** | What Cosmos DB answers when a batch tries to create a document that already exists (409), or when the ETag no longer matches (412). Both mean "someone else got there first" |

**Why a batch, not just a check?** Checking the inbox first is only a fast path. If two copies of a message run at the same moment, both can see "not decided yet". The atomic batch is the real guard: the inbox record can only be created once, and the order write is tied to its ETag, so exactly one batch commits, and the other gets a 409 or 412, re-reads the order, and lands on `DUPLICATE`.

## 1. Start and see the problem (about 5 minutes)

```powershell
.\Start-Lab.ps1 -Lab 2
```

Coming from Lab 1? The browser tab refreshes itself when the new app starts. If you do not see six buttons (**R**, **1** to **5**), press **F5**. Wait for four green pills.

**What you are running now:** the same order service as Lab 1, except that every command carries an operation ID and an expected version. The `OrderDecider` class exists, but **the handler does not call it yet**: it still reserves stock directly, exactly as in Lab 1. That is your job in this lab. First, see what that costs.

### Problem 1: the same operation, five times

**Do:** press **R**, then **4 - Send same operation x5**.

**What happens:** Five separate messages are put on the queue. They have five different message IDs, but all carry **the same operation** (`Ship:NS-10482:v3`). That is exactly what a resend by the sender, an operator replaying messages from a dead-letter queue, or the redelivery you saw in Lab 1 looks like to the handler: one business intention arriving several times. The handler ignores the operation ID and processes each message as if it were new.

**You should see:**

- Order panel: `Requested 1`, **`Reserved 5`** (red), and the red banner *"Reserved 5 for a request of 1: one logical order, more than one business effect."* `Version` stays at **v3**. The **Decisions (audit)** and **Inbox** tables are empty: nothing is being recorded.
- Live log: five `RECEIVED` lines and five `ACCEPTED` lines. The `reserved=` number counts `1, 2, 3, 4, 5`, and each `ACCEPTED` line says *"the order version did not change and no inbox record was written: nothing here remembers this operation"*.
- Labels panel: only **one** label, L-901. The handler only asks the carrier for a label when the order does not have one yet, so the carrier is called once. That check protects the carrier, but not the stock.

**The problem, and why:** One intention was applied five times. Nothing in the system can answer "have I seen this operation before?", so every copy changes the order.

### Problem 2: an old command

**Do:** press **R**, then **5 - Send stale command**.

**What happens:** This sends a command for an *older* operation, `Ship:NS-10482:v2`, which was decided when the order was at version **2**. The order is already at version **3**, so the world has moved on, and this command is out of date. Think of a delayed message from before a cancellation or a correction.

**You should see:**

- Order panel: `Reserved 1`, `Version v3`, `Label L-901`. The Decisions and Inbox tables are empty. **This looks exactly like a healthy order, and that is the point:** nothing on the panel tells you anything is wrong.
- Live log: `RECEIVED op=Ship:NS-10482:v2 expectedVersion=2 ...` followed by `ACCEPTED op=Ship:NS-10482:v2 order v3 -> v3 reserved=1 ...`. Read the two lines together. The command said "I was written for an order at version 2", the order was at version 3, and the handler **accepted it anyway**. The `v3 -> v3` shows it never even compared them.
- Labels panel: one label, L-901, created for this out-of-date command.

**The problem, and why:** The screen looks fine, but the right answer was to **do nothing**. A command that was decided against version 2 of the order is based on facts that are no longer true (think of a message that was delayed past a cancellation or a correction). It should have been rejected: no reservation, no label. Instead, it reserved stock and created a parcel. Duplicates are not the only danger: **old work can be as harmful as duplicate work.** Without comparing the command's expected version with the order's actual version, nothing can tell a stale command from a current one. After your fix, this same button leaves `Reserved 0`, no label, and a `REJECTED_STALE` row.

Now fix both.

## 2. Edit (about 15 minutes on your own)

Open the folder `Labs\Lab2-Identity\start` in your editor and search the whole folder for `TODO Lab 2`. You will find four places, in two files. Do them **in this order**.

### 2.4 Route the command through the decider (`Lab.Functions\ShipOrderFunction.cs`)

**Why first:** Until the handler calls `OrderDecider`, none of your other edits run. Right now, the handler reads the order, adds it to `Reserved`, and saves it: the v0 behavior.

**What to do:** Under `TODO Lab 2.4`, delete the starter block (from the comment `// v0 behavior` down to the line `var decision = new Decision(...)`) and replace it with a single call to the decider. The decider reads the order, decides, writes everything atomically, and returns a `Decision` telling the rest of the handler what happened (`ACCEPTED`, `DUPLICATE`, or `REJECTED_STALE`).

```csharp
var decision = await decider.DecideAsync(command, message.MessageId, message.DeliveryCount, context.InvocationId, cancellationToken);
```

The remaining edits are all in **`Lab.Functions\OrderDecider.cs`**, inside the method `DecideAsync`. Read it top to bottom once: it reads the order, then (after your edits) checks the inbox, checks the version, and writes.

### 2.2 Refuse a stale command

**Where:** `OrderDecider.cs`, `TODO Lab 2.2`. The starter says `var stale = false;`, so no command is ever stale.

**What to do:** A command is stale when the version it expected is not the version the order is at. The command's version is `command.ExpectedVersion`; the order's current version was read just above into `versionBefore`. Compare them.

```csharp
var stale = command.ExpectedVersion != versionBefore;
```

**What this changes:** A stale command will get the outcome `REJECTED_STALE`, and (after 2.3) the order will not be touched.

### 2.1 Recognize a repeat

**Where:** `OrderDecider.cs`, `TODO Lab 2.1`, just after the order is read.

**What to do:** Before deciding anything, look for this operation's inbox record using the helper `TryReadInboxAsync(...)`. If it exists, this operation was already decided, so write an audit entry saying `DUPLICATE` (so the trail shows the repeat), and return a `DUPLICATE` decision **without changing the order**.

```csharp
if (await TryReadInboxAsync(container, command.OperationId, partitionKey, cancellationToken) is not null)
{
    await container.CreateItemAsync(
        Audit(command, Outcomes.Duplicate, messageId, deliveryCount, invocationId, versionBefore, versionBefore),
        partitionKey, cancellationToken: cancellationToken);
    return new Decision(Outcomes.Duplicate, versionBefore, versionBefore, order);
}
```

**What this changes:** A repeat becomes a no-op. But note: there is nothing for it to find yet, because nothing writes the inbox record. That is 2.3.

### 2.3 Commit the decision atomically

**Where:** `OrderDecider.cs`, `TODO Lab 2.3`, at the end of the loop. The starter is the naive write from Lab 1: it adds to `Reserved` and saves, with no inbox record, no version guard, and no audit entry.

**What to do:** replace that write (and its `return`) with **one transactional batch** in the order's partition:

1. **If the command is not stale:** change the order (`Reserved`, `Version`, `UpdatedAt`) and add a `ReplaceItem` for it, with `IfMatchEtag = read.ETag`. That makes the write fail if anyone changed the order since you read it.
2. **Always:** `CreateItem` the inbox record with `Inbox(...)`. Its ID is built from the operation ID, so creating it a second time fails with 409. This is what 2.1 looks for.
3. **Always:** `CreateItem` the audit entry with `Audit(...)`.
4. **Execute** the batch. If it succeeded, return the decision. If it failed with `Conflict` (409) or `PreconditionFailed` (412), someone else decided first: `continue` the loop, so you re-read the order and decide again. This time 2.1 finds the inbox record and answers `DUPLICATE`.

The helpers `Inbox(...)` and `Audit(...)` build the two records for you.

```csharp
var batch = container.CreateTransactionalBatch(partitionKey);

if (!stale)
{
    order.Reserved += command.Quantity;
    order.Version = versionAfter;
    order.UpdatedAt = DateTimeOffset.UtcNow;
    batch.ReplaceItem(order.Id, order, new TransactionalBatchItemRequestOptions { IfMatchEtag = read.ETag });
}

batch.CreateItem(Inbox(command, outcome, messageId, versionBefore, versionAfter));
batch.CreateItem(Audit(command, outcome, messageId, deliveryCount, invocationId, versionBefore, versionAfter));

using var response = await batch.ExecuteAsync(cancellationToken);
if (response.IsSuccessStatusCode)
{
    return new Decision(outcome, versionBefore, versionAfter, order);
}

if (response.StatusCode is HttpStatusCode.Conflict or HttpStatusCode.PreconditionFailed)
{
    continue;   // somebody else decided first: re-read and decide again
}

throw new InvalidOperationException($"The atomic commit failed: {(int)response.StatusCode} {response.ErrorMessage}");
```

2.1 and 2.3 work as a pair: the duplicate check finds nothing until the batch writes the inbox record.

## 3. Run and check (about 8 minutes)

Save both files, then:

```powershell
.\Start-Lab.ps1 -Lab 2     # stops the running app, rebuilds, restarts
.\Check-Lab.ps1 -Lab 2
```

A build error is printed in red with the file and line: fix the typo and run it again. The check resets the order and runs three scenarios against your code. Each FAIL line says what it saw, what it expected, and which TODO to look at.

Then try each scenario by hand, so you can see *why* it passes. Press **R** before each.

| Press | You should see |
| --- | --- |
| **4 Send same operation x5** | `Reserved 1`, `Version v4`. **Decisions (audit)** has five rows: one `ACCEPTED` (`v3 -> v4`), then four `DUPLICATE` (`v4 -> v4`). **Inbox** has one row for `Ship:NS-10482:v3`. The log shows one `ACCEPTED` and four `DUPLICATE ... is already in the inbox. No business change`. Four of the five messages changed nothing |
| **2 Send + abandon after commit** | `Reserved 1`. The first delivery is `ACCEPTED`; the redelivery is a `DUPLICATE`. The Lab 1 failure, fixed |
| **5 Send stale command** | `Reserved 0`, `Version v3` unchanged, one `REJECTED_STALE` row (`Ship:NS-10482:v2 expectedVersion=2 but the order is v3`), and no label |

**If a scenario still fails:**

| Symptom | Likely cause |
| --- | --- |
| `Reserved` still 5 and the Decisions table is empty | 2.4 is not done: the handler still reserves directly |
| Decisions are recorded but there is no `DUPLICATE` | 2.1 is missing, or 2.3 does not write the inbox record (they work as a pair) |
| The stale command still reserves | 2.2: `var stale = false;` is still there |
| Nothing changed at all after your edit | You did not run `.\Start-Lab.ps1 -Lab 2` after saving: the old code is still running |

### What is still broken

Press **R**, then **3 Send + carrier stalls**, and wait about 15 seconds. `Reserved` stays **1**: the stock problem is fixed. But look at **Labels at the carrier**: there are **two** labels again (L-901 and L-902), with `no key`.

The first delivery was accepted and recorded. The carrier then created L-901 but answered too late, so the handler abandoned the message. On the redelivery, the decider correctly said `DUPLICATE` (look at the Decisions table), but the handler still asks the carrier for a label with a brand-new request because it cannot tell its first request got through. **The carrier call is still not safe to repeat.** That is Lab 3.

## Stuck?

- `.\Get-Hint.ps1 -Lab 2`: run it again for the next hint. The third hint is the full solution as a diff.
- Out of time: `.\Start-Lab.ps1 -Lab 2 -Solution` runs the finished code, so you can still try the scenarios above. Lab 3 starts with Lab 2 already done, so you can continue either way.

**Stretch:** the decider returns `DUPLICATE` both for a redelivery of the same message and for a *different* message carrying the same operation. Would a caller want to tell those apart? What would you store in the inbox record to do it? (Hint: the inbox record already keeps the first message's ID.)

Next: [Lab 3](../Lab3-Outbox/LAB.md).
