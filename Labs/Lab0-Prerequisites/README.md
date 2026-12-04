# Lab 0: Prerequisites

Do this **before the session**. Installing the tools and downloading the emulator images takes 30 to 60 minutes and several GB of downloads, and the venue Wi-Fi cannot handle 25 people doing it at once. In the room, we only run a three-minute smoke test.

When you have finished this page, you will have:

1. every tool installed,
2. the emulator images downloaded and the NuGet packages restored,
3. the lab app running once on your machine, showing order **NS-10482**.

If you get stuck, note where, and tell the facilitator at the start of the session. If you cannot install Docker Desktop (for example, on a locked-down work laptop), plan to pair with a neighbor.

---

## 1. Check your machine

| | Minimum | Recommended |
| --- | --- | --- |
| Operating system | Windows 10 or 11, x64 | Windows 11, x64 |
| Memory | 8 GB (pair with someone) | 16 GB |
| CPU | 4 cores | 4 or more cores |
| Free disk | 20 GB | 30 GB |
| Rights | Able to install software, or have it installed for you | Local administrator |

The emulators are the heavy part: the Service Bus emulator needs a SQL Server container (about 2 GB of memory on its own), plus the Cosmos DB emulator.

**Platform support.** Windows x64 is the supported platform. macOS and Linux are expected to work because everything runs on .NET, Docker, and PowerShell, but in-room help is limited. See [section 6](#6-macos-and-linux-best-effort).

---

## 2. Install the tools

Install these in order. The `winget` commands are shortcuts on Windows; the links provide the standard installers.

| # | Tool | Why you need it | Download | Windows shortcut |
| --- | --- | --- | --- | --- |
| 1 | **WSL 2** | Docker Desktop runs Linux containers on top of it | [Install WSL](https://learn.microsoft.com/windows/wsl/install) | `wsl --install` (admin, then restart) |
| 2 | **Docker Desktop** | Runs the Service Bus, Cosmos DB, and storage emulators | [Docker Desktop](https://www.docker.com/products/docker-desktop/) | `winget install Docker.DockerDesktop` |
| 3 | **.NET 10 SDK** | Builds and runs the lab app (C#) | [.NET 10 downloads](https://dotnet.microsoft.com/download/dotnet/10.0) | `winget install Microsoft.DotNet.SDK.10` |
| 4 | **Azure Functions Core Tools v4** | Hosts the Azure Function locally (`func`) | [Core Tools install guide](https://learn.microsoft.com/azure/azure-functions/functions-run-local#install-the-azure-functions-core-tools) | `winget install Microsoft.Azure.FunctionsCoreTools` |
| 5 | **PowerShell 7** | Runs the lab scripts | [Install PowerShell on Windows](https://learn.microsoft.com/powershell/scripting/install/installing-powershell-on-windows) | `winget install Microsoft.PowerShell` |
| 6 | **Git** | Clones the lab repository | [Git downloads](https://git-scm.com/downloads) | `winget install Git.Git` |
| 7 | **An editor** | Reading and editing the C# code | [Visual Studio Code](https://code.visualstudio.com/) with the [C# Dev Kit](https://marketplace.visualstudio.com/items?itemName=ms-dotnettools.csdevkit), or [Visual Studio 2026](https://visualstudio.microsoft.com/vs/) (or 2022 17.14 or later) | `winget install Microsoft.VisualStudioCode` |

Notes:

- **Docker Desktop:** after installing, start it and make sure it is set to **Linux containers** (the default). Docker Desktop is free for personal use, education, and small businesses; larger companies need a paid subscription, so check with your employer. See the [Docker Desktop license terms](https://docs.docker.com/subscription/desktop-license/).
- **Core Tools:** install the latest v4 release. The labs were tested with 4.16. Older releases may not support .NET 10.
- **Open a new terminal after installing**, so the new commands are on your `PATH`.

### You do not need to install

- **The Service Bus emulator, the Cosmos DB emulator, and Azurite, as programs on your machine.** They are Docker containers, so Docker Desktop (tool 2 above) is all you install. `Prepare-Lab.ps1` (step 4) downloads their images once, and `Start-Emulators.ps1` (step 5) starts them. You never configure them by hand. If you already have Azurite installed (`npm install -g azurite`), the scripts use it instead of the container. For background, see the [Service Bus emulator](https://learn.microsoft.com/azure/service-bus-messaging/overview-emulator), the [Cosmos DB Linux emulator,](https://learn.microsoft.com/azure/cosmos-db/emulator-linux) and [Azurite](https://learn.microsoft.com/azure/storage/common/storage-use-azurite) docs.
- **An Azure subscription.** Everything runs locally.

Optional: If you already use the [Windows Cosmos DB emulator](https://learn.microsoft.com/azure/cosmos-db/how-to-develop-emulator), the labs use it instead of the container, but you must change two connection strings from `http://` to `https://` (see [EMULATORS.md](../EMULATORS.md#5-the-cosmos-db-emulator)). If you have not used it before, skip it and use the container.

---

## 3. Check the installations

Open **PowerShell 7** (`pwsh`) and run:

```powershell
docker version            # shows a Client and a Server section (Server missing = Docker Desktop not running)
dotnet --list-sdks        # lists a 10.0.x SDK
func --version            # 4.x
$PSVersionTable.PSVersion # 7.x
git --version
```

Every command must print a version without errors.

---

## 4. Get the code and download everything

This step requires;initializes a good internet connection. Do it at home or at the office, not at the venue.

```powershell
# 1. Clone the repository (use the URL the facilitator sent you)
git clone https://github.com/TaleLearnCode/IdempotencyExactlyOnceAndOtherLiesWeTellOurselves.git
cd IdempotencyExactlyOnceAndOtherLiesWeTellOurselves\Labs

# 2. Allow local scripts for your user (once; skip if you have done this before)
Set-ExecutionPolicy -Scope CurrentUser RemoteSigned

# 3. Download everything: the emulator images (several GB) and the NuGet packages, then build every lab
.\Lab0-Prerequisites\Prepare-Lab.ps1
```

`Prepare-Lab.ps1` checks your tools first and tells you what is missing. It ends with **Everything is downloaded** when all seven lab folders build. It is safe to run again: anything already downloaded is skipped.

Clone to a **short path**, such as `C:\labs`. NuGet package paths are long, and a deep folder can push builds past Windows' 260-character path limit; the script warns you if your path is too long.,

---

## 5. Smoke test: run the lab once

This is the same check we do in the room, so if it passes now, it will pass on the day.

```powershell
.\Start-Emulators.ps1   # first start: SQL Server initializes, allow a few minutes
.\Start-Lab.ps1 -Lab 1  # builds, opens three windows, resets the order, opens the browser
.\Check-Lab.ps1 -Lab 0  # checks the tools, the emulators, and the running lab app
```

**Pass condition:**

- `Check-Lab.ps1 -Lab 0` ends with **Lab 0: PASS**. Each line it prints is one check; a FAIL line says what to fix.
- The browser opens <http://localhost:7403>.
- The four status pills at the top right (Service Bus, Cosmos DB, Function host, Carrier) are all **green**.
- The order panel shows order **NS-10482** with `Requested 1` and `Reserved 0`.
- Pressing **1 Send order (clean)** results in `Reserved 1` and one label, **L-901**.

That is all of Lab 0. Stop the lab app and the emulators so they do not use memory until the session:

```powershell
.\Stop-Lab.ps1
.\Stop-Emulators.ps1
```

On the day, run `Start-Emulators.ps1`, then follow the [lab guides](../README.md#the-labs). The images are already on your machine, so it is quick.

### Ports the labs use

Make sure nothing else on your machine uses these ports during the session:

| Port | Used by |
| --- | --- |
| 5672, 5300 | Service Bus emulator |
| 8081, 1234 | Cosmos DB emulator (API, Data Explorer) |
| 10000 to 10002 | Azurite (storage for the Function host) |
| 7401 | Azure Functions host |
| 7402 | Mock carrier API |
| 7403 | Lab web client |

### If something goes wrong

| Symptom | Fix |
| --- | --- |
| `docker version` has no Server section | Start Docker Desktop and wait until it says it is running |
| `func` or `dotnet` not found | Open a new terminal; if that does not help, reinstall and check the "add to PATH" option |
| `Start-Emulators.ps1` times out | The first start is slow. Run it again with `-TimeoutSeconds 600`, and give Docker Desktop at least 4 GB of memory (Settings, Resources) |
| A status pill stays red | See the troubleshooting table in [EMULATORS.md](../EMULATORS.md#7-troubleshooting) |
| "Port ... is in use by a program that is not a lab window" | Another program holds 7401, 7402, or 7403. Find it with `Get-NetTCPConnection -LocalPort 7403 -State Listen` and close it |

---

## 6. macOS and Linux (best effort)

The same tools exist for macOS and Linux:

- [Docker Desktop for Mac](https://docs.docker.com/desktop/setup/install/mac-install/) or [Docker Engine for Linux](https://docs.docker.com/engine/install/)
- [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)
- [Azure Functions Core Tools v4](https://learn.microsoft.com/azure/azure-functions/functions-run-local#install-the-azure-functions-core-tools) (Homebrew: `brew tap azure/functions && brew install azure-functions-core-tools@4`)
- [PowerShell 7 for macOS](https://learn.microsoft.com/powershell/scripting/install/installing-powershell-on-macos) or [for Linux](https://learn.microsoft.com/powershell/scripting/install/installing-powershell-on-linux)

Run the scripts from `pwsh`. `Start-Emulators.ps1` works as on Windows, but `Start-Lab.ps1` opens its three console windows the Windows way, so on macOS and Linux start the three apps yourself, each in its own terminal, from the `Labs` folder:

```bash
dotnet build Lab1-BreakIt/start/Northstar.Labs.slnx
dotnet run --project Lab1-BreakIt/start/Lab.Carrier --no-build
dotnet run --project Lab1-BreakIt/start/Lab.Web --no-build
cd Lab1-BreakIt/start/Lab.Functions && dotnet run --no-build
```

For a later lab, replace `Lab1-BreakIt/start` with that lab's folder, for example, `Lab2-Identity/start`. `Check-Lab.ps1`, `Get-Hint.ps1` and `Reset-Lab.ps1` work as on Windows. `Stop-Lab.ps1` does not: stop the three apps with Ctrl+C. `Prepare-Lab.ps1` works, and `Check-Lab.ps1 -Lab 0` checks your machine.

Then open <http://localhost:7403> and press **R** to reset the order.

On Apple Silicon, turn on Rosetta (x86/amd64 emulation) in Docker Desktop's settings. See [EMULATORS.md](../EMULATORS.md#6-apple-silicon-windows-on-arm-and-other-arm64-machines) for ARM64 notes.
