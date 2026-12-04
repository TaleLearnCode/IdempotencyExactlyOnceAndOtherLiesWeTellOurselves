<#
.SYNOPSIS
    Starts the lab app for one lab: builds it, starts the mock carrier (port 7402), the web client (port 7403) and the
    Azure Functions host (port 7401) in their own windows, resets the lab order, then opens the web client.
    A lab app that is already running is stopped first, so after an edit just run it again to rebuild and restart.

      .\Start-Lab.ps1 -Lab 2              runs Lab2-Identity\start (the code you edit)
      .\Start-Lab.ps1 -Lab 2 -Solution    runs Lab2-Identity\solution (to catch up, or to compare)
      .\Start-Lab.ps1 -Version v1         runs src\v1 (maintainers: the canonical code)

    Versions (folders under src\):
      v0  the naive order service (Lab 1)
      v1  + inbox, expected version and an atomic decision (Lab 2)
      v2  + outbox and an idempotent carrier call (Lab 3)
      v3  + reconciler and a guarded repair (Lab 4)

.DESCRIPTION
    Requires the Service Bus and Cosmos DB emulators. Start them once with .\Start-Emulators.ps1, or pass
    -StartEmulators. Azurite (storage for the Functions host) is started automatically if it is not running.

    The lab queue "lab-ship-commands" is listed in emulators\servicebus\Config.json, which the Service Bus emulator
    loads when it starts, so you do not create anything by hand.

    Ports used by the labs: Functions host 7401, mock carrier 7402, web client 7403.
    (Shared emulators: Service Bus 5672, Cosmos DB 8081, Azurite 10000.)

.PARAMETER Lab
    Which lab to run, 1 to 4: its start folder, or its solution folder with -Solution.
    Only one app runs at a time, because they share the ports.

.PARAMETER Solution
    With -Lab: run the lab's solution folder instead of its start folder.

.PARAMETER Version
    Run a canonical version under src\ instead of a lab folder: v0 (the default when -Lab is not given), v1, v2 or v3.

.PARAMETER StartEmulators
    Run .\Start-Emulators.ps1 first.

.PARAMETER NoBrowser
    Start everything but do not open the browser.

.PARAMETER NoReset
    Do not reset the lab order after start-up.

.PARAMETER NoBuild
    Skip dotnet build (use when nothing has changed).
#>
[CmdletBinding(DefaultParameterSetName = 'Version')]
param(
    [Parameter(ParameterSetName = 'Lab', Mandatory)]
    [ValidateRange(1, 4)]
    [int]$Lab,
    [Parameter(ParameterSetName = 'Lab')]
    [switch]$Solution,
    [Parameter(ParameterSetName = 'Version')]
    [ValidateSet('v0', 'v1', 'v2', 'v3')]
    [string]$Version = 'v0',
    [switch]$StartEmulators,
    [switch]$NoBrowser,
    [switch]$NoReset,
    [switch]$NoBuild
)

$ErrorActionPreference = 'Stop'

$labsRoot     = $PSScriptRoot
if ($PSCmdlet.ParameterSetName -eq 'Lab') {
    $labFolder = @{ 1 = 'Lab1-BreakIt'; 2 = 'Lab2-Identity'; 3 = 'Lab3-Outbox'; 4 = 'Lab4-Reconcile' }[$Lab]
    if ($Lab -eq 1 -and $Solution) { throw 'Lab 1 has no edits, so there is no solution folder. Run .\Start-Lab.ps1 -Lab 1' }
    $kind    = if ($Solution) { 'solution' } else { 'start' }
    $appRoot = Join-Path $labsRoot "$labFolder/$kind"
    $appName = "Lab $Lab $kind"
} else {
    $appRoot = Join-Path $labsRoot "src/$Version"
    $appName = "Lab $Version"
}
if (-not (Test-Path (Join-Path $appRoot 'Northstar.Labs.slnx'))) {
    throw "$appRoot is missing. Maintainers: generate the lab folders with .\scripts\New-LabFolders.ps1"
}
$slnFile      = Join-Path $appRoot 'Northstar.Labs.slnx'
$functionDir  = Join-Path $appRoot 'Lab.Functions'
$functionProj = Join-Path $functionDir 'Lab.Functions.csproj'
$carrierProj  = Join-Path $appRoot 'Lab.Carrier/Lab.Carrier.csproj'
$webProj      = Join-Path $appRoot 'Lab.Web/Lab.Web.csproj'
$functionPort = 7401
$carrierPort  = 7402
$webPort      = 7403

function Test-TcpPort([string]$HostName, [int]$Port) {
    # 'localhost' resolves to ::1 first, and a refused IPv6 connect can use up the whole 500 ms before the
    # IPv4 fallback runs (Azurite listens on 127.0.0.1 only) - so probe each loopback address directly.
    $addresses = if ($HostName -eq 'localhost') { @('127.0.0.1', '::1') } else { @($HostName) }
    foreach ($address in $addresses) {
        try {
            $client = New-Object System.Net.Sockets.TcpClient
            $async  = $client.BeginConnect($address, $Port, $null, $null)
            $ok     = $async.AsyncWaitHandle.WaitOne(500) -and $client.Connected
            $client.Close()
            if ($ok) { return $true }
        } catch { }
    }
    return $false
}

function Open-Window([string]$Title, [string]$WorkingDirectory, [string]$Command) {
    $shell = if (Get-Command pwsh -ErrorAction SilentlyContinue) { 'pwsh' } else { 'powershell' }
    $inner = "`$Host.UI.RawUI.WindowTitle = '$Title'; Set-Location -LiteralPath '$WorkingDirectory'; $Command"
    Start-Process -FilePath $shell -ArgumentList @('-NoExit', '-NoProfile', '-Command', "`"$inner`"")
}

if ($StartEmulators) {
    & (Join-Path $labsRoot 'Start-Emulators.ps1')
}

# --- Pre-flight -----------------------------------------------------------------------------------
if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) {
    throw 'The .NET SDK (dotnet) was not found. Install the .NET 10 SDK.'
}
if (-not (Get-Command func -ErrorAction SilentlyContinue)) {
    throw 'Azure Functions Core Tools (func) was not found. Install v4 - see EMULATORS.md.'
}

$missing = @()
if (-not (Test-TcpPort 'localhost' 5672)) { $missing += 'Service Bus emulator (5672)' }
if (-not (Test-TcpPort 'localhost' 8081)) { $missing += 'Cosmos DB emulator (8081)' }
if ($missing.Count -gt 0) {
    throw "Not running: $($missing -join ', '). Run .\Start-Emulators.ps1 first (or pass -StartEmulators). See EMULATORS.md."
}

# Storage for the Functions host: start Azurite if it isn't running (local azurite, else the container).
& (Join-Path $labsRoot 'scripts/Start-Azurite.ps1')

# A lab app that is already running (this lab or another) is stopped first: its windows hold the ports and lock the
# build output. So after an edit, running this script again is all it takes to rebuild and restart.
$wasRunning = Test-TcpPort 'localhost' $webPort
& (Join-Path $labsRoot 'Stop-Lab.ps1') -Quiet

foreach ($port in $functionPort, $carrierPort, $webPort) {
    if (Test-TcpPort 'localhost' $port) {
        throw "Port $port is in use by a program that is not a lab window. Close it (see the ports table in Lab0-Prerequisites\README.md)."
    }
}

# --- Build ----------------------------------------------------------------------------------------
if (-not $NoBuild) {
    Write-Host "Building $appName..."
    $buildOutput = dotnet build $slnFile --nologo -v quiet 2>&1
    if ($LASTEXITCODE -ne 0) {
        $buildOutput | Select-String ': error ' | ForEach-Object { $_.Line.Trim() } | Sort-Object -Unique |
            ForEach-Object { Write-Host "  $_" -ForegroundColor Red }
        throw 'The build failed (errors above). Fix them, save, and run this script again.'
    }
}

# --- Windows --------------------------------------------------------------------------------------
# 'dotnet run' (not 'func start') so the isolated-worker extensions load from the build output. The Functions SDK turns
# 'dotnet run' into 'func start' in the output folder and ignores launchSettings.json arguments, so the port (7401)
# comes from "Host": { "LocalHttpPort": 7401 } in local.settings.json.
Open-Window "$appName - Mock carrier"  $appRoot     "dotnet run --project '$carrierProj' --no-build"
Open-Window "$appName - Web client"    $appRoot     "dotnet run --project '$webProj' --no-build"
Open-Window "$appName - Function host" $functionDir "dotnet run --project '$functionProj' --no-build"

Write-Host 'Waiting for the carrier and the web client ' -NoNewline
for ($i = 0; $i -lt 60 -and -not ((Test-TcpPort 'localhost' $carrierPort) -and (Test-TcpPort 'localhost' $webPort)); $i++) {
    Write-Host '.' -NoNewline
    Start-Sleep -Milliseconds 500
}
Write-Host ''

# The Function host opens its HTTP port once it has started; its listener picks up messages shortly after.
Write-Host "Waiting for the Function host on port $functionPort " -NoNewline
for ($i = 0; $i -lt 120 -and -not (Test-TcpPort 'localhost' $functionPort); $i++) {
    Write-Host '.' -NoNewline
    Start-Sleep -Milliseconds 500
}
if (Test-TcpPort 'localhost' $functionPort) { Write-Host ' ready.' -ForegroundColor Green }
else { Write-Host ' not yet (check the Function host window).' -ForegroundColor Yellow }

if (-not $NoReset) {
    Write-Host 'Resetting the lab order (creates the Cosmos database/container on first run)...'
    try {
        Invoke-RestMethod -Method Post -Uri "http://localhost:$webPort/api/reset" -TimeoutSec 120 | Out-Null
    } catch {
        Write-Warning "Reset failed: $($_.Exception.Message). Press R in the web client to try again."
    }
}

# On a restart the browser tab is already open: the page reloads itself when it notices a different lab is running.
if (-not $NoBrowser -and -not $wasRunning) {
    Start-Process "http://localhost:$webPort"
}
if ($wasRunning) {
    Write-Host 'Your browser tab will refresh by itself. If its buttons still look like the previous lab, press F5.' -ForegroundColor DarkGray
}

Write-Host ''
Write-Host "$appName is running." -ForegroundColor Green
Write-Host "  Web client    http://localhost:$webPort"
Write-Host "  Mock carrier  http://localhost:$carrierPort"
Write-Host "  Function host port $functionPort (wait for 'ShipOrder' in its log before you press Send)"
if ($PSCmdlet.ParameterSetName -eq 'Lab') {
    Write-Host ''
    Write-Host "  Check your work  .\Check-Lab.ps1 -Lab $Lab"
    if ($Lab -ge 2 -and -not $Solution) { Write-Host "  Stuck?           .\Get-Hint.ps1 -Lab $Lab" }
}
