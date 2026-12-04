# Demos

Demo code for *Idempotency, Exactly-Once, and Other Lies We Tell Ourselves*.

Every demo is **independent**: its own Visual Studio `.slnx` solution, its own queues and Cosmos DB database, its own port numbers, and its own documents (see below). All demos run **locally** against shared emulators, so they can all be running at the same time during the session.

## Quick start

Prerequisites (Docker Desktop, .NET 10 SDK, Azure Functions Core Tools v4, PowerShell) and details are in [EMULATORS.md](EMULATORS.md).

```powershell
.\Start-Emulators.ps1     # Service Bus, Cosmos DB and storage emulators (once)
.\Start-AllDemos.ps1      # start every demo   (or run a single demo's Start-Demo.ps1)
.\Stop-Emulators.ps1      # stop everything and discard emulator data
```

## Documents in each demo

| File | Audience | What it is |
| --- | --- | --- |
| `README.md` | Attendees reviewing on their own | What the demo shows, how it works, how to run it and what to try. **Start here.** |
| `SOLUTION-GUIDE.md` | Anyone who wants to read the code | A tour of the Visual Studio solution: what each project and file is, what it does, and how the pieces fit together at run time. |
| `DEMO-SCRIPT.md` | The presenter, on stage | Step-by-step: what to press, what is on screen, and the exact words to say. |
| `FACILITATOR-GUIDE.md` | The presenter, before and around the talk | Setup, checklists, timing, rescue plans, likely questions and technical reference. |

## Demos

| # | Folder | Question it answers | Ports |
| --- | --- | --- | --- |
| 1 | [Demo1-MessageCameBack](Demo1-MessageCameBack/README.md) | What happens when state commits but settlement doesn't? | Functions 7101, web client 7201 |
| 2 | [Demo2-CarrierAlreadyDidIt](Demo2-CarrierAlreadyDidIt/README.md) | What does a timeout mean, and what does a naive retry do? | Web client 7102, mock carrier 7202. **Needs no emulators.** |
| 3 | [Demo3-HardenedSystem](Demo3-HardenedSystem/README.md) | Same failures, hardened design: what happens to the business state? | Functions 7103, mock carrier 7203, web client 7303 |
| 4 | [Demo4-Recovery](Demo4-Recovery/README.md) | The incident already happened: can the system explain it and repair it safely? | Web client 7104, mock carrier 7204. Needs only the Cosmos DB emulator. |


## Layout

```
Demos\
  docker-compose.yml            shared emulators
  Start-Emulators.ps1           start/prepare emulators
  Stop-Emulators.ps1
  Start-AllDemos.ps1            emulators + every Demo*\Start-Demo.ps1
  EMULATORS.md                  emulator setup, adding queues/topics/subscriptions, ports, troubleshooting
  emulators\servicebus\Config.json   GENERATED from the demos' fragments
  scripts\Update-ServiceBusConfig.ps1     regenerate the presentation Config.json
  scripts\Install-ServiceBusConfig.ps1    back up + install it into your own Service Bus emulator (and restore)
  scripts\Start-Azurite.ps1
  Demo1-MessageCameBack\
    Demo1.MessageCameBack.slnx
    README.md                   attendee guide
    SOLUTION-GUIDE.md           tour of the solution and its code
    DEMO-SCRIPT.md              on-stage script
    FACILITATOR-GUIDE.md        presenter reference
    Start-Demo.ps1
    emulator\servicebus-entities.json   this demo's Service Bus entities
    src\...
  Demo2-CarrierAlreadyDidIt\           no emulators needed: mock carrier API + Northstar web client
    Demo2.CarrierAlreadyDidIt.slnx
    README.md                   attendee guide
    SOLUTION-GUIDE.md           tour of the solution and its code
    DEMO-SCRIPT.md              on-stage script
    FACILITATOR-GUIDE.md        presenter reference
    Start-Demo.ps1
    src\...
  Demo3-HardenedSystem\               hardened design: atomic decision, inbox, outbox, idempotent carrier
    Demo3.HardenedSystem.slnx
    README.md                   attendee guide
    SOLUTION-GUIDE.md           tour of the solution and its code
    DEMO-SCRIPT.md              on-stage script
    FACILITATOR-GUIDE.md        presenter reference
    Start-Demo.ps1
    emulator\servicebus-entities.json
    src\...
  Demo4-Recovery\                     reconcile, plan, guarded repair (Cosmos DB emulator only)
    Demo4.Recovery.slnx
    README.md                   attendee guide
    SOLUTION-GUIDE.md           tour of the solution and its code
    DEMO-SCRIPT.md              on-stage script
    FACILITATOR-GUIDE.md        presenter reference
    Start-Demo.ps1
    src\...
```

## Adding a demo

1. Create `DemoN-Name\` with its own `.slnx`, `README.md`, `SOLUTION-GUIDE.md`, `DEMO-SCRIPT.md`, `FACILITATOR-GUIDE.md` and `Start-Demo.ps1` (use Demo 1's as the model).
2. Use the reserved Functions host port (7100 + N) and prefix its entities and Cosmos database with `demoN`.
3. If it uses Service Bus, list its queues/topics/subscriptions in `DemoN-Name\emulator\servicebus-entities.json`; `Start-Emulators.ps1` and `Start-AllDemos.ps1` pick it up automatically. (Demos 2 and 4 use no Service Bus and have no fragment.)
