# Lab 3: Contain the outside world

**About 8 minutes. Two files, two short edits.** After Lab 2, the stock is reserved once, but a carrier stall still ships the order twice. The carrier is not part of your Cosmos DB transaction, and a timeout tells you nothing about whether the label was created. Here you make the carrier call safe to repeat.

**Pass:** `.\Check-Lab.ps1 -Lab 3` stalls the carrier after it creates the label. The retry is answered `Idempotent-Replayed,` and exactly **one** label exists.

## The problem you are solving

Your order service has to change two things that belong to two different systems: its own order in Cosmos DB, and the label at the carrier. **No transaction spans both.** Whichever you do first, a failure in between leaves them out of step:

| Order of work | If it fails in between | Result |
| --- | --- | --- |
| Save the order, then call the carrier | the Function crashes after the save | the order says "shipping", and no label is ever created |
| Call the carrier, then save the order | The function crashes after the call | A parcel ships that your database knows nothing about |
| Retry after a timeout (what the handler did in Lab 2) | The first call actually worked | Two labels |

You cannot make the two systems atomic. What you *can* do is make each step **durable** and **safe to repeat**:

1. **Outbox.** The decision does not call the carrier. Instead, it writes an *outbox record* ("a label must be created for operation `Ship:NS-10482:v3`") in the **same Cosmos DB batch** as the order change. Either both are saved, or neither is, so an accepted order can never lose its label request, and a duplicate never creates a second request.
2. **Relay with an idempotency key.** A background `OutboxRelay` (inside the Function app) reads pending outbox records and calls the carrier, retrying until it gets an answer. Every attempt sends the **same** `Idempotency-Key`. When the carrier sees a key it has already processed, it returns the **original** label, marked `Idempotent-Replayed: true`, instead of creating a new one.

The carrier side is provided: it already understands `Idempotency-Key`. Your job is the two ends: write the outbox record, and send the key.

### Words you will see

| Word | Meaning |
| --- | --- |
| **Outbox record** | A document in Cosmos DB: "this operation still needs a label". Status `Pending` until the carrier has answered, then `Published` |
| **Relay** | The background loop that finds `Pending` outbox records, calls the carrier, and marks them `Published`. It retries every half second until it succeeds |
| **Idempotency key** | A value you send with a request so the other side can recognize a repeat of the *same* request. Same key, same result |
| **Idempotent-Replayed** | A response header from the carrier meaning "I have seen this key: here is the original answer, I did nothing new" |

## 1. Start and see the problem (about 4 minutes)

```powershell
.\Start-Lab.ps1 -Lab 3
```

If the buttons look like the previous lab's, press **F5** in the browser. Wait for four green pills.

**What you are running:** The Lab 2 solution (the decider is already wired in) with one big change: **the handler no longer calls the carrier at all.** That job now belongs to the relay, and the relay works from outbox records. But nothing writes outbox records yet. That is edit 3.1.

**Do:** Press **R**, then **1 Send order (clean)**. Wait a few seconds.

**What happens:** The message is received, the decider accepts it and commits the order, and the handler completes the message. Nothing ever asks the carrier for a label, because nothing told the relay there is work to do.

**You should see:**

- Order panel: `Reserved 1`, `Version v4`, and one `ACCEPTED` row in the Decisions table plus one Inbox row. The `Label` field stays `-`.
- **There is no Outbox table.** It only appears once an outbox record exists.
- Labels panel: **No labels.**
- Live log: `RECEIVED` → `ACCEPTED ... (order + inbox + audit in one commit)` → `SETTLED`. No `RELAY` lines, no carrier lines.

**The problem, and why:** The stock is reserved, but the customer's parcel will never ship. With the carrier call gone from the handler and no outbox record written, the intention "create a label" is simply lost. This is the failure the outbox exists to prevent: the work to be done must be recorded **in the same transaction** as the state change that makes it necessary.

## 2. Edit

Open `Labs\Lab3-Outbox\start` and search for `TODO Lab 3`. There are two places, in two files.

### 3.1 Write the outbox record in the same batch (`Lab.Functions\OrderDecider.cs`)

**Where:** Inside the `if (!stale)` block of `DecideAsync`, just after the order's `ReplaceItem`. That block runs only for a decision that is going to be accepted, which is exactly when a label is needed. A duplicate or stale command must not create work.

**What to do:** add one more `CreateItem` to the *same* batch, for a new `OutboxRecord`:

- `Id`: `outbox:` followed by the operation ID. This is the same trick as the inbox: an ID built from the operation can exist only once, so the same operation can never produce two label requests.
- `OrderId` and `OperationId`: so the relay knows which order and operation this is for.
- `Status` starts as `Pending` by default; you do not set it.

```csharp
batch.CreateItem(new OutboxRecord
{
    Id = $"outbox:{command.OperationId}",
    OrderId = command.OrderId,
    OperationId = command.OperationId
});
```

**What this changes:** the order change, the inbox record, the audit entry, and the outbox record are now saved together or not at all. Once it is saved, the relay will find it.

### 3.2 Send an idempotency key (`Lab.Functions\OutboxRelay.cs`)

**Where:** `OutboxRelay.cs`, `TODO Lab 3.2`, where the relay builds its `POST /labels` request. The starter says `string? key = null;`, so the request carries no key, and the carrier cannot recognize a repeat.

**What to do:** Make a key and add it to the request as the `Idempotency-Key` header (the header name is `LabDefaults.IdempotencyKeyHeader`). The one rule that matters: **the key must be the same on every attempt for the same operation.** Build it from the operation (`record.OperationId`), which never changes. A key made from a new `Guid` or the clock would be different on every retry, and it would protect nothing.

```csharp
var key = record.OperationId;
request.Headers.Add(LabDefaults.IdempotencyKeyHeader, key);
```

**What this changes:** The first attempt and every retry now say "this is request `Ship:NS-10482:v3`". The carrier remembers the key with the label it created, and answers a repeat with that label.

## 3. Run and check (about 8 minutes)

Save both files, then:

```powershell
.\Start-Lab.ps1 -Lab 3
.\Check-Lab.ps1 -Lab 3
```

A build error is printed in red with the file and line. The check sends a clean order and then a stalling one, and says what it saw.

Then try it by hand.

**Press R, then 1 (clean).** Now an **Outbox** table appears. You should see one row: `Ship:NS-10482:v3`, `Published`, `1` attempt, label `L-901`. The Labels panel shows L-901 with `key Ship:NS-10482:v3`. The decision was committed first; the label followed, from the relay. Note that the Function never called the carrier itself.

**Press R, then 3 (carrier stalls), and watch the log for about 15 seconds.** This is the Lab 1 and Lab 2 failure, replayed against your fix. Read the log in order:

| Log line (shortened) | What it means |
| --- | --- |
| `ACCEPTED ... v3 -> v4`, `SETTLED` | The decision is committed with its outbox record, and the message is done. From here the relay is on its own |
| `RELAY outbox ... attempt 1: POST /labels Idempotency-Key=Ship:NS-10482:v3` | The relay asks the carrier for the label, with your key |
| carrier `COMMITTED label L-901 ... key=Ship:NS-10482:v3`, then `STALLING` | The carrier created the label, then held its answer for 10 seconds |
| `RELAY carrier call failed: no response after 5000 ms (did it work? we cannot tell). Outbox stays Pending; trying again.` | The relay timed out. It does **not** assume failure and does **not** give up: the record stays `Pending` |
| `RELAY outbox ... attempt 2: POST /labels Idempotency-Key=Ship:NS-10482:v3` | The retry, with the **same key** |
| carrier `REPLAYED Idempotency-Key ... seen before: returning the ORIGINAL label L-901. No new label.` | The carrier recognized the key and did nothing new |
| `RELAY ... Published: label L-901 (Idempotent-Replayed ...)` | The relay marks the outbox record as `Published` |
| carrier `RESPONSE LOST` | The late answer for attempt 1 arrives, and nobody is listening. Harmless now |

**The end state:** `Reserved 1`. **Exactly one label**, L-901. The Outbox row shows `Published`, `2` attempts, and `L-901 (replayed)`. The timeout was an unknown outcome, and the retry was safe because it could not create anything new.

**If something is off:**

| Symptom | Likely cause |
| --- | --- |
| No Outbox table after pressing 1 | 3.1 is not done, or the app was not restarted after saving |
| Outbox row stays `Pending` | The relay cannot reach the carrier. Check the Mock carrier window and the pills; look for `RELAY carrier call failed` in the log |
| Two labels with `no key` (a stall) | 3.2 is not done. You have an outbox, which makes the call reliable, but no key, which makes it safe to repeat. You need both |
| Two labels with *different* keys | The key changes per attempt (a `GUID`, a timestamp). It must come from the operation |

## Stuck?

- `.\Get-Hint.ps1 -Lab 3`, then again for the next hint. The third hint is the full solution as a diff.
- Out of time: `.\Start-Lab.ps1 -Lab 3 -Solution` runs the finished code. Lab 4 starts with Labs 2 and 3 already done.

**Stretch:** change the key to `DateTime.UtcNow.Ticks.ToString()`, run `.\Start-Lab.ps1 -Lab 3`, press **R** then **3**, and watch **L-902** come back. Then explain in one sentence why a key that changes on every attempt protects nothing.

Next: [Lab 4](../Lab4-Reconcile/LAB.md).
