# Local emulators for the demos

All demos run **fully locally** against emulators, so conference Wi-Fi can't break them. This file explains the shared setup, how to add the queues, topics, and subscriptions a demo needs, the port map, and what to do when something doesn't start.

---

## 1. How it fits together

One shared set of emulators serves every demo. Demos stay independent because each owns its **own queues/topics, its own Cosmos DB database and its own ports**; nothing is shared except the emulator processes.

| Emulator | Image | Host ports |
| --- | --- | --- |
| Azure Service Bus emulator | one you already run (e.g. from the installer repo, with the presentation `Config.json` installed), otherwise the `mcr.microsoft.com/azure-messaging/servicebus-emulator` container (started only if nothing is on `5672`) | `5672` (AMQP), `5300` (health) |
| SQL Server (backing store for the container version of the Service Bus emulator) | `mcr.microsoft.com/azure-sql-edge:latest` (multi-arch, native on ARM64) | not published |
| Azure Cosmos DB emulator | **Windows emulator** on the host (preferred, `https://localhost:8081`), or the Linux "vNext" container `mcr.microsoft.com/cosmosdb/linux/azure-cosmos-emulator:vnext-preview` (started only if nothing is on `8081`) | `8081` (API); `1234` (Data Explorer, container only) |
| Azurite (storage for Azure Functions) | a locally installed `azurite` if present, otherwise `mcr.microsoft.com/azure-storage/azurite` | `10000`–`10002` (started only if nothing already listens on `10000`) |

Everything is defined in [`docker-compose.yml`](docker-compose.yml).

### Port map (so all demos can run at the same time)

| Demo | Functions host | Other ports |
| --- | --- | --- |
| Shared emulators | | 5672, 5300, 8081, 1234 (container only), 10000–10002 |
| Demo 1: The Message Came Back | **7101** | web client **7201** |
| Demo 2: The Carrier Already Did It | web client **7102** | mock carrier API **7202** (needs no emulators) |
| Demo 3: The Hardened System | **7103** | mock carrier API **7203**, web client **7303** |
| Demo 4: Recovery | none | web client 7104, mock carrier 7204 (needs only the Cosmos DB emulator) |

Entity names are prefixed per demo (`demo1-…`, `demo2-…`) and so are Cosmos databases (`demo1`, `demo2`, …).

---

## 2. Prerequisites

- **Docker Desktop** (Linux containers). The stack needs a few GB of free memory; the SQL Server container alone wants about 2 GB.
- **.NET 10 SDK** (Visual Studio support for `.slnx` needs a current VS 2022 17.14+ or VS 2026, or use the `dotnet` CLI).
- **Azure Functions Core Tools v4** (`func`).
- **Azurite** is optional to install (`npm install -g azurite`). If it isn't installed and nothing is on port 10000, the start scripts run it from Docker instead.
- **PowerShell** (7+ recommended; Windows PowerShell 5.1 works).
- First run only: internet access to pull the images. **Pull them before the event**; after that no connection is needed.

---

## 3. Starting and stopping

```powershell
# from the Demos folder
.\Start-Emulators.ps1        # regenerate the Service Bus config, start containers, wait until ready
.\Start-AllDemos.ps1         # emulators + every demo (opens windows for each)
.\Demo1-MessageCameBack\Start-Demo.ps1    # a single demo (emulators must already be running)
.\Stop-Emulators.ps1         # stop and remove the containers (all emulator data is discarded)
```

`Start-AllDemos.ps1 -SkipEmulators` assumes the emulators are already up. `-NoWatch` skips the dashboard windows and does not open the browser.

The first start pulls images and the SQL Server container initialises, which can take a couple of minutes. After that, start-up is quicker.

---

## 4. Service Bus emulator: adding queues, topics and subscriptions

The Service Bus emulator has **no management plane**: an entity exists only if it is listed in its `Config.json` **when the emulator starts**. You can't create queues at run time with `az`, the Azure portal or the Administration client.

To keep demos independent, **each demo lists its own entities** in a small fragment file:

```
Demos\
  emulators\servicebus\Config.json            <- GENERATED (do not edit by hand)
  scripts\Update-ServiceBusConfig.ps1         <- merges the fragments
  Demo1-MessageCameBack\emulator\servicebus-entities.json   <- demo 1's entities
  Demo2-...\emulator\servicebus-entities.json
```

### Using your own Service Bus emulator (installer repo): back up, then install the presentation `Config.json`

If you already run the Service Bus emulator from a clone of the installer repo, that emulator uses **its own** `Config.json`. `Start-Emulators.ps1` notices anything already listening on port 5672 and doesn't start a second one. You then need to swap in the presentation's config, and keep your original so you can put it back.

The presentation's config is [`emulators/servicebus/Config.json`](emulators/servicebus/Config.json). It lists every demo's queues, topics and subscriptions, in the same namespace name (`sbemulatorns`) the installer uses by default. The location of your emulator's file depends on where you cloned the repo. Typically `<clone>\ServiceBus-Emulator\Config\Config.json`, for example:

```
C:\Repos\azure-service-bus-emulator-installer\ServiceBus-Emulator\Config\Config.json
```

**With the script (recommended).** From the `Demos` folder:

```powershell
# 1. Back up your existing config and install the presentation config, then restart the emulator
.\scripts\Install-ServiceBusConfig.ps1 `
  -TargetPath 'C:\Repos\azure-service-bus-emulator-installer\ServiceBus-Emulator\Config\Config.json' `
  -RestartContainer servicebus-emulator

# 2. Later, put your original config back
.\scripts\Install-ServiceBusConfig.ps1 -Restore `
  -TargetPath 'C:\Repos\azure-service-bus-emulator-installer\ServiceBus-Emulator\Config\Config.json' `
  -RestartContainer servicebus-emulator
```

The script regenerates the presentation config first, saves your current file next to it as `Config.json.bak-<yyyyMMdd-HHmmss>` (it never overwrites an earlier backup, and skips the backup if the file is already the presentation config), then copies the new file in. `-Restore` copies the newest backup back. Set the `SERVICEBUS_EMULATOR_CONFIG` environment variable to avoid typing `-TargetPath`. Use `-WhatIf` to preview. Confirm the container name with `docker ps`.

**By hand:**

```powershell
$cfg = 'C:\Repos\azure-service-bus-emulator-installer\ServiceBus-Emulator\Config\Config.json'

# Back up (keep this file safe)
Copy-Item $cfg "$cfg.bak-$(Get-Date -Format yyyyMMdd-HHmmss)"

# Install the presentation config
Copy-Item .\emulators\servicebus\Config.json $cfg -Force

# Restart the emulator so it reloads the file
docker restart servicebus-emulator

# To restore later
Copy-Item "$cfg.bak-<timestamp>" $cfg -Force
docker restart servicebus-emulator
```

Other queues you had in your own config will **not** exist while the presentation config is installed, which is why the backup matters. Whenever you add or change entities in a demo's fragment, run the install script again.

### Steps

1. Open (or create) the demo's `emulator\servicebus-entities.json` and add what the demo needs. Prefix every name with the demo (`demo3-…`). Names must be unique across all demos.
2. Run `.\Start-Emulators.ps1 -RestartServiceBus`. This regenerates `Config.json` from every fragment and restarts the Service Bus emulator so it re-reads the file. (If the emulators are stopped, plain `.\Start-Emulators.ps1` is enough.) If you run your own emulator from the installer repo, use `.\scripts\Install-ServiceBusConfig.ps1` instead (see above).
3. Confirm: `.\Start-Emulators.ps1` ends with a healthy Service Bus emulator, and the demo can send to the entity.

To regenerate `Config.json` without touching Docker: `.\scripts\Update-ServiceBusConfig.ps1`.

Without the script: edit `emulators\servicebus\Config.json` directly (same structure as below, inside `UserConfig.Namespaces[0]`) and restart the emulator with `docker compose restart servicebus`. The next run of `Update-ServiceBusConfig.ps1` overwrites those hand edits, so move them into a fragment.

### Fragment format

A fragment has two arrays, `Queues` and `Topics` (either may be empty).

```json
{
  "Queues": [
    {
      "Name": "demo3-replacement-commands",
      "Properties": {
        "DeadLetteringOnMessageExpiration": false,
        "DefaultMessageTimeToLive": "PT1H",
        "DuplicateDetectionHistoryTimeWindow": "PT10M",
        "ForwardDeadLetteredMessagesTo": "",
        "ForwardTo": "",
        "LockDuration": "PT1M",
        "MaxDeliveryCount": 10,
        "RequiresDuplicateDetection": true,
        "RequiresSession": true
      }
    }
  ],
  "Topics": [
    {
      "Name": "demo3-order-events",
      "Properties": {
        "DefaultMessageTimeToLive": "PT1H",
        "DuplicateDetectionHistoryTimeWindow": "PT10M",
        "RequiresDuplicateDetection": false
      },
      "Subscriptions": [
        {
          "Name": "carrier",
          "Properties": {
            "DeadLetteringOnMessageExpiration": false,
            "DefaultMessageTimeToLive": "PT1H",
            "LockDuration": "PT1M",
            "MaxDeliveryCount": 10,
            "ForwardDeadLetteredMessagesTo": "",
            "ForwardTo": "",
            "RequiresSession": false
          },
          "Rules": [
            {
              "Name": "ship-only",
              "Properties": {
                "FilterType": "Correlation",
                "CorrelationFilter": { "Label": "Ship" }
              }
            }
          ]
        }
      ]
    }
  ]
}
```

Notes:

- **Duplicate detection and sessions are entity-creation settings**: `RequiresDuplicateDetection` and `RequiresSession` can't be changed later, only by editing the config and restarting. A queue that needs both (as the hardened demo does) must declare both here.
- Durations are ISO 8601 (`PT1M` = one minute, `PT10M` = ten minutes).
- Subscriptions are created with the topic. A `Rules` array is optional; omit it for a subscription that receives everything.
- Messages and entities are not persisted across emulator restarts.
- Emulator limits (entity counts, unsupported features, etc.) change between releases. Check the current Service Bus emulator documentation before relying on an unusual feature.

### Connection string

```
Endpoint=sb://localhost;SharedAccessKeyName=RootManageSharedAccessKey;SharedAccessKey=SAS_KEY_VALUE;UseDevelopmentEmulator=true;
```

`SAS_KEY_VALUE` is a literal placeholder, not something to replace. Every demo uses this same string.

---

## 5. Cosmos DB emulator

The demos work with either of two emulators. **Whichever one is listening on port 8081 is used.**

### Option A: the Windows Cosmos DB Emulator (default settings)

This is the emulator installed on the presenter's machine. It serves HTTPS, so the connection strings in Demo 1's `appsettings.json` and `local.settings.json` must use `https://localhost:8081/`.

- Endpoint `https://localhost:8081/`. Its Data Explorer is at <https://localhost:8081/_explorer/index.html>.
- Well-known development key (the same for everyone, safe to commit):
  `C2y6yDjf5/R+ob0N8A7Cgv30VRDJIWEHLM+4QDU5DE2nQ9nDuVTqobD4b8mGGyPMbIZnqyMsEcaGQy67XIw/Jw==`
- Connection string: `AccountEndpoint=https://localhost:8081/;AccountKey=<key above>;`
  (The emulator's Quickstart page shows exactly this.)
- Start it from the Start menu or the system tray, and wait for its Quickstart page ("Your Azure Cosmos DB emulator is running"). `Start-Emulators.ps1` notices it on port 8081 and does **not** start the Linux container.
- This emulator is a classic, mature one that supports transactional batches and the change feed, which the later demos need. It is x64-only software; on Windows on ARM it runs under emulation.

### Option B: the Linux container (for machines without the Windows emulator)

**The committed connection strings currently use `http://localhost:8081/`**, because the container serves plain HTTP. Pointing an `https://` connection string at it fails with "SSL connection could not be established ... Cannot determine the frame size" (and the reset step just keeps retrying). If you switch to the Windows emulator, change those two files back to `https://`.

- If nothing is listening on port 8081, `Start-Emulators.ps1` starts the `vnext-preview` container, with Data Explorer at <http://localhost:1234>.
- It serves **plain HTTP** by default. Change `https://` to `http://` in the Cosmos connection strings: `src/Demo*/…/local.settings.json` and `appsettings.json`. If your image version serves HTTPS instead, leave them as `https://`.
- It is newer and doesn't support everything the cloud service does. Demo 1 only uses point reads, replaces and upserts. Later demos use **transactional batches** and the **change feed**: verify those against it early, and check its documentation for the supported feature list.

### For both

- The emulator starts **empty**. Each demo creates its own database and container the first time its `reset` command runs, so there is nothing to pre-create. (The Linux container is in memory, so its data is lost on restart.)
- The demo code detects a `localhost` endpoint and switches to **gateway mode** and accepts the emulator's self-signed certificate automatically. No certificate installation is needed.
- The Windows emulator also exposes a MongoDB API port (10255); the demos don't use it.

---

## 6. Apple Silicon, Windows on ARM and other ARM64 machines

The Service Bus emulator image is published for both x64 and ARM64, and the compose file backs it with **Azure SQL Edge** (also multi-arch) rather than `mssql/server`, which is x64-only: under emulation on Windows on ARM that container would not start, so the Service Bus emulator never came up. Other emulated x64 containers can be slower, use more memory and occasionally be unreliable. The Cosmos DB and Azurite images may have native ARM64 variants.

If you hit problems on ARM64:

- On Apple Silicon, enable Docker Desktop's x64/AMD64 emulation (Rosetta) in its settings.
- Give Docker more memory (4 GB or more) and allow extra start-up time (`-TimeoutSeconds 600` on `Start-Emulators.ps1`).
- Check the current Service Bus emulator documentation for ARM64 support; this changes between releases.
- If the Service Bus emulator can't run at all, the fallback is a real Azure Service Bus namespace (see each demo's script appendix). The Cosmos DB and Azurite emulators can still be used with it.

Attendees' machines may differ from the presenter's, so check this section first when someone reports start-up failures.

---

## 7. Troubleshooting

| Symptom | Likely cause | Fix |
| --- | --- | --- |
| `Start-Emulators.ps1`: "Docker was not found" / "daemon is not running" | Docker Desktop not installed or not started | Install and start Docker Desktop (Linux containers) |
| Service Bus emulator exits right away | SQL Server not ready yet, bad `Config.json`, or password rule | `docker compose logs servicebus sqlserver`; re-run `Start-Emulators.ps1`; check `Config.json` is valid JSON |
| `MSSQL_SA_PASSWORD` rejected | Password doesn't meet SQL Server rules | Set a strong password in the `MSSQL_SA_PASSWORD` environment variable before starting |
| "entity not found" when sending | Queue/topic missing from `Config.json` at emulator start | Add it to the demo's fragment and run `Start-Emulators.ps1 -RestartServiceBus` |
| Port already in use (5672, 8081, 1234, 10000…) | Another service (or an old container) holds the port | Stop it, or `Stop-Emulators.ps1`, then start again. Port 8081 in use by the Windows emulator is expected: it is used instead of the container |
| Cosmos client throws SSL/connection errors | The scheme doesn't match the emulator: the Windows emulator uses `https://`, the Linux container usually `http://` | Make the scheme in the connection string match the emulator (section 5) |
| Cosmos `reset` retries "not ready yet" for a long time | Emulator still starting | Wait; it retries for about a minute |
| Function host fails with a storage error | No storage emulator on port 10000 | `Start-Emulators.ps1` starts Azurite; or run your own Azurite |
| Everything is slow on first start | Image pull + SQL Server initialisation | Pre-pull images (`docker compose pull`) before the event |

Useful commands:

```powershell
docker compose -f .\docker-compose.yml ps
docker compose -f .\docker-compose.yml logs -f servicebus
docker compose --profile azurite -f .\docker-compose.yml pull     # pre-pull all images
```
