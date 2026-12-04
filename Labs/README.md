# Hands-on labs: Idempotency, Exactly-Once, and Other Lies We Tell Ourselves

The hands-on edition of the talk. You grow one application, the Northstar Parts order service, across four labs.
Each lab fixes one failure from the story of Riley Morgan's order **NS-10482**.

## Before you start

You need Docker Desktop, the .NET 10 SDK, Azure Functions Core Tools v4, PowerShell 7, and Git, and the emulator images must already be downloaded.

**If you have not done the pre-work, start with [Lab 0: Prerequisites](Lab0-Prerequisites/README.md).** It includes download links, the minimum laptop specs, a script that downloads everything, and a smoke test. The downloads are several GB, so do this before the session. If you are in the room and not set up, pair with a neighbor.

## The story in one paragraph

Riley Morgan orders one part from Northstar Parts. The order travels as a message on a Service Bus queue. An Azure Function picks it up, reserves one unit of stock in Cosmos DB, and asks the shipping carrier for a label. Every one of those services works exactly as documented, yet Riley's order ends up reserved twice and shipped twice. In Lab 1 you make that happen on your own machine; in Labs 2 to 4 you fix it, and repair the damage.

## The labs

| Lab | Guide | Time | You build | Pass condition |
| --- | --- | --- | --- | --- |
| 0 | [Prerequisites](Lab0-Prerequisites/README.md) | Pre-work, plus 3 minutes in the room | nothing | `.\Check-Lab.ps1 -Lab 0` is all green |
| 1 | [Break it](Lab1-BreakIt/LAB.md) | 7 minutes | nothing: observe and explain | You reproduce a double reservation and a double label, and say which step was not idempotent |
| 2 | [Give the operation an identity](Lab2-Identity/LAB.md) | 12 minutes | inbox, expected version, one atomic batch | Five messages for one operation, `Reserved` stays 1; a stale command is rejected |
| 3 | [Contain the outside world](Lab3-Outbox/LAB.md) | 8 minutes | outbox, `Idempotency-Key` | A carrier stall leaves exactly one label, and the retry is `Idempotent-Replayed` |
| 4 | [Reconcile and repair](Lab4-Reconcile/LAB.md) | 9 minutes | plan, guarded and recorded repair | Repairing twice leaves one repair record and a consistent order |

**You can do these labs on your own, without a facilitator.** Each guide explains what the system is doing, exactly what you should see on screen, and why it is a problem, then what to change and why. The times above are the targets for a live session; on your own, allow roughly double. Start with [Lab 0](Lab0-Prerequisites/README.md), then do the labs in order.

Each lab folder has a `start` folder (the code you edit, marked with `TODO Lab N.x` comments), a `solution` folder (Labs 2 to 4), and `hints`. Each is a complete app with the same four projects.

## The scripts

Run them from this `Labs` folder, in PowerShell 7.

| Script | What it does |
| --- | --- |
| `.\Start-Emulators.ps1` | Starts the Service Bus, Cosmos DB, and storage emulators. Once per session |
| `.\Start-Lab.ps1 -Lab 2` | Stops any running lab app, builds that lab's `start` folder, starts it in three windows, and resets the order. **Run it again after every edit.** Add `-Solution` to run the finished code instead |
| `.\Check-Lab.ps1 -Lab 2` | Runs the lab's scenarios against your running code and prints PASS or FAIL, with the reason |
| `.\Get-Hint.ps1 -Lab 2` | The next hint: where to look, then what to change, then the full solution as a diff |
| `.\Reset-Lab.ps1` | Puts the order back to a clean start (the same as R in the web client). `-Incident` seeds the Lab 4 damage |
| `.\Stop-Lab.ps1` | Closes the three lab windows |
| `.\Stop-Emulators.ps1` | Stops the emulators and discards their data |

`Check-Lab.ps1` for Labs 2 to 4 resets the order and sends its own messages, so whatever is on screen is replaced.

**Fallen behind?** `.\Start-Lab.ps1 -Lab N -Solution` runs the finished code for that lab, and the next lab's `start` folder includes all earlier labs. The story matters more than the typing.

## How the app is built

| Project | Role |
| --- | --- |
| `Lab.Shared` | Models, names, and the Cosmos client factory |
| `Lab.Functions` | `ShipOrderFunction` (the queue handler), plus `OrderDecider` from Lab 2 and `OutboxRelay` from Lab 3 |
| `Lab.Carrier` | Mock carrier API with in-memory labels. It honors an `Idempotency-Key` from Lab 2 on |
| `Lab.Web` | The web client: buttons, the order and label panels, the live log, and `GET /api/state`; `Reconciler` in Lab 4 |

| Thing | Value |
| --- | --- |
| Function host | port 7401 |
| Mock carrier | port 7402 |
| Web client | <http://localhost:7403> |
| Service Bus queue | `lab-ship-commands` (in `emulators/servicebus/Config.json`) |
| Cosmos DB | database `lab`, container `order-workflow`, partition key `/orderId` |
| Emulators | Service Bus 5672, Cosmos DB 8081 (Data Explorer 1234), Azurite 10000 |

`GET http://localhost:7403/api/state` returns everything stored for the order, plus the carrier's labels, as JSON. `Check-Lab.ps1` reads it.

## More detail

- [EMULATORS.md](EMULATORS.md): how the emulators are started, the Cosmos DB emulator options, ARM64 notes, and troubleshooting.
- [FACILITATOR-GUIDE.md](FACILITATOR-GUIDE.md): for whoever runs the session: preparation, decision points, fixing common problems, and the offline kit.
- Maintainers: the lab folders are generated from the canonical code in `src/` with `.\scripts\New-LabFolders.ps1`. Never edit them by hand. See [src/README.md](src/README.md).
