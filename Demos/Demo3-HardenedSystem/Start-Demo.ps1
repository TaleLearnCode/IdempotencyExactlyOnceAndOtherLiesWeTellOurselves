<#
.SYNOPSIS
    Starts Demo 3 (The Hardened System): builds it, then starts the mock carrier (7203), the Azure Functions host (7103)
    and the web client (7303) in their own windows and opens the web client in your browser.

.DESCRIPTION
    Requires the shared Service Bus and Cosmos DB emulators. Start them once for all demos with ..\Start-Emulators.ps1,
    or pass -StartEmulators. Azurite (storage) is started automatically if it is not running.

    This demo uses its own queue (demo3-ship-commands). If the Service Bus emulator was started BEFORE that queue was added
    to its Config.json, restart it:  ..\Start-Emulators.ps1 -RestartServiceBus   (see ..\EMULATORS.md, "Adding queues").

    Ports used by this demo: Functions host 7103, mock carrier 7203, web client 7303.
    (Shared emulators: Service Bus 5672, Cosmos DB 8081.)

.PARAMETER StartEmulators
    Run ..\Start-Emulators.ps1 first.

.PARAMETER NoBrowser
    Start the demo but do not open the browser.

.PARAMETER NoWatch
    Do not open the browser (used by ..\Start-AllDemos.ps1 -NoWatch). Same effect as -NoBrowser.

.PARAMETER NoBuild
    Skip dotnet build (use when nothing has changed).
#>
[CmdletBinding()]
param(
    [switch]$StartEmulators,
    [switch]$NoBrowser,
    [switch]$NoWatch,
    [switch]$NoBuild
)

$ErrorActionPreference = 'Stop'

$demoRoot     = $PSScriptRoot
$demosRoot    = Split-Path -Path $demoRoot -Parent
$solution     = Join-Path $demoRoot 'Demo3.HardenedSystem.slnx'
$functionDir  = Join-Path $demoRoot 'src/Demo3.Functions'
$functionProj = Join-Path $functionDir 'Demo3.Functions.csproj'
$carrierProj  = Join-Path $demoRoot 'src/Demo3.CarrierApi/Demo3.CarrierApi.csproj'
$webProj      = Join-Path $demoRoot 'src/Demo3.Web/Demo3.Web.csproj'
$functionPort = 7103
$carrierPort  = 7203
$webPort      = 7303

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
    & (Join-Path $demosRoot 'Start-Emulators.ps1')
}

# --- Pre-flight -----------------------------------------------------------------------------------
$missing = @()
if (-not (Test-TcpPort 'localhost' 5672))  { $missing += 'Service Bus emulator (5672)' }
if (-not (Test-TcpPort 'localhost' 8081))  { $missing += 'Cosmos DB emulator (8081)' }
# Storage for the Functions host: start Azurite if it isn't running (local azurite, else the container).
& (Join-Path $demosRoot 'scripts/Start-Azurite.ps1')

if ($missing.Count -gt 0) {
    throw "Not running: $($missing -join ', '). Run ..\Start-Emulators.ps1 first (or pass -StartEmulators). See ..\EMULATORS.md."
}
if (-not (Get-Command func -ErrorAction SilentlyContinue)) {
    throw 'Azure Functions Core Tools (func) was not found. Install v4 - see ..\EMULATORS.md.'
}
if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) {
    throw 'The .NET SDK (dotnet) was not found. Install the .NET 10 SDK.'
}

# --- Build ------------------------------------------------------------------------------------------
if (-not $NoBuild) {
    Write-Host 'Building Demo 3...'
    dotnet build $solution --nologo -v quiet
    if ($LASTEXITCODE -ne 0) { throw 'dotnet build failed.' }
}

# --- Windows ----------------------------------------------------------------------------------------
if (Test-TcpPort 'localhost' $carrierPort) {
    Write-Warning "Port $carrierPort is already in use - is the Demo 3 carrier already running? Not starting another."
} else {
    Open-Window 'Demo 3 - Mock carrier' $demoRoot "dotnet run --project '$carrierProj' --no-build"
}

if (Test-TcpPort 'localhost' $functionPort) {
    Write-Warning "Port $functionPort is already in use - is the Demo 3 Function host already running? Not starting another."
} else {
    # 'dotnet run' (not 'func start') so the isolated-worker extensions load from the build output. The Functions SDK
    # turns 'dotnet run' into 'func start' in the output folder and ignores launchSettings.json arguments, so the port
    # (7103) comes from "Host": { "LocalHttpPort": 7103 } in local.settings.json.
    Open-Window 'Demo 3 - Function host' $functionDir "dotnet run --project '$functionProj' --no-build"
}

if (Test-TcpPort 'localhost' $webPort) {
    Write-Warning "Port $webPort is already in use - is the Demo 3 web client already running? Not starting another."
} else {
    Open-Window 'Demo 3 - Web client' $demoRoot "dotnet run --project '$webProj' --no-build"
}

# Wait for the web client and the carrier before opening the browser.
for ($i = 0; $i -lt 60 -and -not ((Test-TcpPort 'localhost' $webPort) -and (Test-TcpPort 'localhost' $carrierPort)); $i++) {
    Start-Sleep -Milliseconds 500
}

if (-not $NoBrowser -and -not $NoWatch) {
    Start-Process "http://localhost:$webPort"
}

Write-Host ''
Write-Host "Demo 3 is starting: web client http://localhost:$webPort, mock carrier http://localhost:$carrierPort, Functions host on port $functionPort." -ForegroundColor Green
Write-Host "When the Function host log lists 'ShipOrder', press Reset in the web client, then A, B, C (and D)."
