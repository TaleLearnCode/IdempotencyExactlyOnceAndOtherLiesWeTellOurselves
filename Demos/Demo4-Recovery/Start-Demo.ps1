<#
.SYNOPSIS
    Starts Demo 4 (Recovery): builds it, then starts the mock carrier (7204) and the web client (7104) in their own windows
    and opens the web client in your browser.

.DESCRIPTION
    Requires only the shared Cosmos DB emulator (port 8081). No Service Bus, no Azure Functions host and no Azurite are needed.
    Start the emulators once for all demos with ..\Start-Emulators.ps1, or pass -StartEmulators.

    Ports used by this demo: web client 7104, mock carrier 7204.
    (Shared emulator: Cosmos DB 8081.)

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

$demoRoot    = $PSScriptRoot
$demosRoot   = Split-Path -Path $demoRoot -Parent
$solution    = Join-Path $demoRoot 'Demo4.Recovery.slnx'
$carrierProj = Join-Path $demoRoot 'src/Demo4.CarrierApi/Demo4.CarrierApi.csproj'
$webProj     = Join-Path $demoRoot 'src/Demo4.Web/Demo4.Web.csproj'
$carrierPort = 7204
$webPort     = 7104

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
if (-not (Test-TcpPort 'localhost' 8081)) {
    throw 'Cosmos DB emulator (8081) is not running. Run ..\Start-Emulators.ps1 first (or pass -StartEmulators). See ..\EMULATORS.md.'
}
if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) {
    throw 'The .NET SDK (dotnet) was not found. Install the .NET 10 SDK.'
}

# --- Build ------------------------------------------------------------------------------------------
if (-not $NoBuild) {
    Write-Host 'Building Demo 4...'
    dotnet build $solution --nologo -v quiet
    if ($LASTEXITCODE -ne 0) { throw 'dotnet build failed.' }
}

# --- Windows ----------------------------------------------------------------------------------------
if (Test-TcpPort 'localhost' $carrierPort) {
    Write-Warning "Port $carrierPort is already in use - is the Demo 4 carrier already running? Not starting another."
} else {
    Open-Window 'Demo 4 - Mock carrier' $demoRoot "dotnet run --project '$carrierProj' --no-build"
}

if (Test-TcpPort 'localhost' $webPort) {
    Write-Warning "Port $webPort is already in use - is the Demo 4 web client already running? Not starting another."
} else {
    Open-Window 'Demo 4 - Web client' $demoRoot "dotnet run --project '$webProj' --no-build"
}

# Wait for the web client and the carrier before opening the browser.
for ($i = 0; $i -lt 60 -and -not ((Test-TcpPort 'localhost' $webPort) -and (Test-TcpPort 'localhost' $carrierPort)); $i++) {
    Start-Sleep -Milliseconds 500
}

if (-not $NoBrowser -and -not $NoWatch) {
    Start-Process "http://localhost:$webPort"
}

Write-Host ''
Write-Host "Demo 4 is starting: web client http://localhost:$webPort, mock carrier http://localhost:$carrierPort." -ForegroundColor Green
Write-Host "Press 'Seed the incident' (R) in the web client, then Reconcile, Plan, Apply, Reconcile again."
