<#
.SYNOPSIS
    Starts Demo 1 (The Message Came Back): builds it, resets the demo order, starts the Azure Functions host
    on port 7101 and the web client on port 7201 in their own windows, then opens the web client in your browser.

.DESCRIPTION
    Requires the shared Service Bus and Cosmos DB emulators. Start them once for all demos with
    ..\Start-Emulators.ps1, or pass -StartEmulators. Azurite (storage) is started automatically if it is not running.

    Ports used by this demo: Functions host 7101, web client 7201. (Shared emulators: Service Bus 5672, Cosmos DB 8081.)

.PARAMETER StartEmulators
    Run ..\Start-Emulators.ps1 first.

.PARAMETER NoWeb
    Do not start the web client (the Function still runs; use the console to drive the demo).

.PARAMETER NoBrowser
    Start the web client but do not open the browser.

.PARAMETER Console
    Also open the classic console 'watch' dashboard in its own window.

.PARAMETER NoWatch
    Do not open any extra windows or the browser (implies -NoBrowser). The console dashboard itself is opt-in via -Console.

.PARAMETER NoBuild
    Skip dotnet build (use when nothing has changed).
#>
[CmdletBinding()]
param(
    [switch]$StartEmulators,
    [switch]$NoWatch,
    [switch]$NoWeb,
    [switch]$NoBrowser,
    [switch]$Console,
    [switch]$NoBuild
)

$ErrorActionPreference = 'Stop'

$demoRoot    = $PSScriptRoot
$demosRoot   = Split-Path -Path $demoRoot -Parent
$solution    = Join-Path $demoRoot 'Demo1.MessageCameBack.slnx'
$functionDir = Join-Path $demoRoot 'src/Demo1.Functions'
$functionProj = Join-Path $functionDir 'Demo1.Functions.csproj'
$consoleProj = Join-Path $demoRoot 'src/Demo1.Console/Demo1.Console.csproj'
$functionPort = 7101
$webProj      = Join-Path $demoRoot 'src/Demo1.Web/Demo1.Web.csproj'
$webPort      = 7201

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
if (Test-TcpPort 'localhost' $functionPort) {
    Write-Warning "Port $functionPort is already in use - is Demo 1 already running? Continuing anyway."
}
if (-not (Get-Command func -ErrorAction SilentlyContinue)) {
    throw 'Azure Functions Core Tools (func) was not found. Install v4 - see ..\EMULATORS.md.'
}

# --- Build, then reset the demo order ---------------------------------------------------------------
if (-not $NoBuild) {
    Write-Host 'Building Demo 1...'
    dotnet build $solution --nologo -v quiet
    if ($LASTEXITCODE -ne 0) { throw 'dotnet build failed.' }
}

Write-Host 'Resetting the demo order (creates the Cosmos database/container on first run)...'
dotnet run --project $consoleProj --no-build -- reset
if ($LASTEXITCODE -ne 0) { throw 'Resetting the order failed.' }

# --- Windows ----------------------------------------------------------------------------------------
# 'dotnet run' (not 'func start') so the isolated-worker extensions load from the build output. The Functions SDK turns
# 'dotnet run' into 'func start' in the output folder and ignores launchSettings.json arguments, so the port (7101)
# comes from "Host": { "LocalHttpPort": 7101 } in local.settings.json.
Open-Window 'Demo 1 - Function host' $functionDir "dotnet run --project '$functionProj' --no-build"

if (-not $NoWeb) {
    if (Test-TcpPort 'localhost' $webPort) {
        Write-Warning "Port $webPort is already in use - is the Demo 1 web client already running? Not starting another."
    } else {
        Open-Window 'Demo 1 - Web client' $demoRoot "dotnet run --project '$webProj' --no-build"
        if (-not $NoBrowser -and -not $NoWatch) {
            for ($i = 0; $i -lt 40 -and -not (Test-TcpPort 'localhost' $webPort); $i++) { Start-Sleep -Milliseconds 500 }
            Start-Process "http://localhost:$webPort"
        }
    }
}

if ($Console) {
    Open-Window 'Demo 1 - Dashboard' $demoRoot "dotnet run --project '$consoleProj' --no-build -- watch"
}

Write-Host ''
Write-Host "Demo 1 is starting (Functions host on port $functionPort)." -ForegroundColor Green
if (-not $NoWeb) { Write-Host "Web client: http://localhost:$webPort  (buttons: Reset, Send + inject failure, Send clean)" -ForegroundColor Green }
Write-Host "When the host log shows 'NaiveReserve', press 'Send' in the web client, or run:  dotnet run --project src/Demo1.Console -- send"
