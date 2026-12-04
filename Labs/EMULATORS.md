# Local emulators for the labs

Everything runs on your own machine against emulators, so no Azure account and no internet connection are needed once the images are pulled.
This file covers the prerequisites, how to start and stop the emulators, the port map, the two Cosmos DB emulator options, and troubleshooting.

---

## 1. What runs where

| Emulator | Image | Host ports |
| --- | --- | --- |
| Azure Service Bus emulator | `mcr.microsoft.com/azure-messaging/servicebus-emulator` (started only if nothing is already on `5672`) | `5672` (AMQP), `5300` (health) |
| SQL Server (backing store for the Service Bus emulator) | `mcr.microsoft.com/azure-sql-edge:latest` (multi-arch) | not published |
| Azure Cosmos DB emulator | Windows emulator on the host (`https://localhost:8081`), or the Linux "vNext" container `mcr.microsoft.com/cosmosdb/linux/azure-cosmos-emulator:vnext-preview` (started only if nothing is on `8081`) | `8081` (API); `1234` (Data Explorer, container only) |
| Azurite (storage for Azure Functions) | a locally installed `azurite` if present, otherwise `mcr.microsoft.com/azure-storage/azurite` | `10000` to `10002` (started only if nothing listens on `10000`) |

The containers are defined in [`docker-compose.yml`](docker-compose.yml).

### Port map

| Part of the lab app | Port |
| --- | --- |
| Azure Functions host | 7401 |
| Mock carrier API | 7402 |
| Web client | 7403 |
| Service Bus emulator | 5672 (health 5300) |
| Cosmos DB emulator | 8081 |
| Azurite | 10000 to 10002 |

Entities are prefixed `lab-` (queue `lab-ship-commands`) and the Cosmos database is `lab`.

---

## 2. Prerequisites

Step-by-step install instructions, download links and the minimum laptop spec are in [Lab 0: Prerequisites](Lab0-Prerequisites/README.md). In short:

- **Docker Desktop** (Linux containers). The stack needs a few GB of free memory; the SQL Server container alone wants about 2 GB.
- **.NET 10 SDK** (Visual Studio support for `.slnx` needs a current VS 2022 17.14+ or VS 2026, or use the `dotnet` CLI).
- **Azure Functions Core Tools v4** (`func`).
- **PowerShell** (7+ recommended; Windows PowerShell 5.1 works).
- **Azurite** is optional to install (`npm install -g azurite`). If it is not installed and nothing is on port 10000, the start scripts run it from Docker instead.
- **Pull the images before the session** (first run needs internet): `docker compose --profile servicebus --profile cosmos --profile azurite pull`.

---

## 3. Starting and stopping

```powershell
# from the Labs folder
.\Start-Emulators.ps1        # start the containers, wait until each emulator is ready
.\Start-Lab.ps1              # build and start the lab app (emulators must already be running)
.\Stop-Emulators.ps1         # stop and remove the containers (all emulator data is discarded)
```

`.\Start-Lab.ps1 -StartEmulators` runs `Start-Emulators.ps1` first. The first start pulls images and the SQL Server container initialises, which can take a couple of minutes. After that, start-up is quicker.

---

## 4. The Service Bus emulator and its `Config.json`

The Service Bus emulator has **no management plane**: a queue exists only if it is listed in [`emulators/servicebus/Config.json`](emulators/servicebus/Config.json) **when the emulator starts**. The lab queue `lab-ship-commands` is already in that file, so you create nothing by hand.

If you change the file, restart the emulator so it re-reads it: `.\Start-Emulators.ps1 -RestartServiceBus`.

### Using your own Service Bus emulator (installer repo)

If you already run the emulator from your own clone of the [installer repo](https://github.com/Azure/azure-service-bus-emulator-installer), `Start-Emulators.ps1` notices it on port 5672 and does not start a second one. That emulator uses **its own** `Config.json`, so install the lab file into it (this backs up your original first):

```powershell
.\scripts\Install-ServiceBusConfig.ps1 `
  -TargetPath 'C:\Repos\azure-service-bus-emulator-installer\ServiceBus-Emulator\Config\Config.json' `
  -RestartContainer servicebus-emulator

# Later, put your original config back
.\scripts\Install-ServiceBusConfig.ps1 -Restore `
  -TargetPath 'C:\Repos\azure-service-bus-emulator-installer\ServiceBus-Emulator\Config\Config.json' `
  -RestartContainer servicebus-emulator
```

Other queues you had in your own config will not exist while the lab config is installed, which is why the backup matters.

### Connection string

```
Endpoint=sb://localhost;SharedAccessKeyName=RootManageSharedAccessKey;SharedAccessKey=SAS_KEY_VALUE;UseDevelopmentEmulator=true;
```

`SAS_KEY_VALUE` is a literal placeholder, not something to replace.

---

## 5. The Cosmos DB emulator

**Whichever emulator is listening on port 8081 is used.**

- **Linux container (the default in this repo).** If nothing listens on port 8081, `Start-Emulators.ps1` starts the `vnext-preview` container, with Data Explorer at <http://localhost:1234>. It serves **plain HTTP**, which is why the connection strings in each version's `Lab.Functions/local.settings.json` and `Lab.Web/appsettings.json` (under `src/v0` to `src/v3`) use `http://localhost:8081/`. Its data is in memory and is lost on restart.
- **Windows Cosmos DB Emulator.** If you run it, it serves **HTTPS** at `https://localhost:8081/` (Data Explorer at <https://localhost:8081/_explorer/index.html>). Change `http://` to `https://` in those two connection strings, in every version you run. Wait for its Quickstart page before starting the lab.

Both use the well-known development key that is already in the connection strings. The emulator starts empty: the lab creates its database and container the first time **Reset** runs. The app detects a `localhost` endpoint and switches to gateway mode and accepts the emulator's self-signed certificate automatically, so no certificate installation is needed.

---

## 6. Apple Silicon, Windows on ARM and other ARM64 machines

The compose file backs the Service Bus emulator with **Azure SQL Edge**, which is multi-arch, rather than `mssql/server`, which is x64-only and does not start under emulation on Windows on ARM. Other emulated x64 containers can be slower and use more memory.

If you hit problems on ARM64:

- On Apple Silicon, enable Docker Desktop's x64/AMD64 emulation (Rosetta) in its settings.
- Give Docker more memory (4 GB or more) and allow extra start-up time (`-TimeoutSeconds 600` on `Start-Emulators.ps1`).
- Check the current Service Bus emulator documentation for ARM64 support; this changes between releases.

---

## 7. Troubleshooting

| Symptom | Likely cause | Fix |
| --- | --- | --- |
| `Start-Emulators.ps1`: "Docker was not found" / "daemon is not running" | Docker Desktop not installed or not started | Install and start Docker Desktop (Linux containers) |
| Service Bus emulator exits right away | SQL Server not ready yet, bad `Config.json`, or password rule | `docker compose logs servicebus sqlserver`; re-run `Start-Emulators.ps1`; check `Config.json` is valid JSON |
| `MSSQL_SA_PASSWORD` rejected | Password does not meet SQL Server rules | Set a strong password in the `MSSQL_SA_PASSWORD` environment variable before starting |
| "entity not found" when sending | Queue missing from `Config.json` at emulator start | Check `emulators/servicebus/Config.json`, then `Start-Emulators.ps1 -RestartServiceBus` |
| Port already in use (5672, 8081, 1234, 10000, 7401 to 7403) | Another service, an old container or an earlier lab run holds the port | Stop it, or run `Stop-Emulators.ps1`, then start again. Port 8081 in use by the Windows emulator is expected |
| Cosmos client throws SSL/connection errors | The scheme does not match the emulator: the Windows emulator uses `https://`, the Linux container usually `http://` | Make the scheme in the connection strings match the emulator (section 5) |
| Reset retries "not ready yet" for a long time | Emulator still starting | Wait; it retries for about a minute |
| Function host fails with a storage error | No storage emulator on port 10000 | `Start-Emulators.ps1` starts Azurite; or run your own |
| Everything is slow on first start | Image pull and SQL Server initialisation | Pre-pull the images before the session |

Useful commands:

```powershell
docker compose -f .\docker-compose.yml ps
docker compose -f .\docker-compose.yml logs -f servicebus
docker compose --profile servicebus --profile cosmos --profile azurite -f .\docker-compose.yml pull
```
