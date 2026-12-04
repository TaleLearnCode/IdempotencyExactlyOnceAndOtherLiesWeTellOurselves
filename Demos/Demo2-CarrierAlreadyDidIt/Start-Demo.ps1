<#
.SYNOPSIS
    Starts Demo 2 (The Carrier Already Did It): builds it, starts the mock carrier API (port 7202) and the Northstar
    web client (port 7102) in their own windows, then opens the web client in your browser.

.DESCRIPTION
    Demo 2 needs NO emulators: no Service Bus, no Cosmos DB, no Docker, no Azurite. Everything runs in two .NET processes,
    which makes it the easiest demo to bring back up if something else on the machine is misbehaving.

    Ports used by this demo: web client 7102, mock carrier API 7202.

.PARAMETER NoBrowser
    Start the demo but do not open the browser.

.PARAMETER NoWatch
    Do not open the browser (used by ..\Start-AllDemos.ps1 -NoWatch). Same effect as -NoBrowser.

.PARAMETER NoBuild
    Skip dotnet build (use when nothing has changed).
#>
[CmdletBinding()]
param(
    [switch]$NoBrowser,
    [switch]$NoWatch,
    [switch]$NoBuild
)

$ErrorActionPreference = 'Stop'

$demoRoot   = $PSScriptRoot
$solution   = Join-Path $demoRoot 'Demo2.CarrierAlreadyDidIt.slnx'
$carrierProj = Join-Path $demoRoot 'src/Demo2.CarrierApi/Demo2.CarrierApi.csproj'
$webProj     = Join-Path $demoRoot 'src/Demo2.Web/Demo2.Web.csproj'
$carrierPort = 7202
$webPort     = 7102

function Test-TcpPort([string]$HostName, [int]$Port) {
    # 'localhost' resolves to ::1 first, and a refused IPv6 connect can use up the whole 500 ms before the
    # IPv4 fallback runs - so probe each loopback address directly.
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

if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) {
    throw 'The .NET SDK (dotnet) was not found. Install the .NET 10 SDK.'
}

# --- Build ------------------------------------------------------------------------------------------
if (-not $NoBuild) {
    Write-Host 'Building Demo 2...'
    dotnet build $solution --nologo -v quiet
    if ($LASTEXITCODE -ne 0) { throw 'dotnet build failed.' }
}

# --- Windows ----------------------------------------------------------------------------------------
if (Test-TcpPort 'localhost' $carrierPort) {
    Write-Warning "Port $carrierPort is already in use - is the Demo 2 carrier already running? Not starting another."
} else {
    Open-Window 'Demo 2 - Mock carrier' $demoRoot "dotnet run --project '$carrierProj' --no-build"
}

if (Test-TcpPort 'localhost' $webPort) {
    Write-Warning "Port $webPort is already in use - is the Demo 2 web client already running? Not starting another."
} else {
    Open-Window 'Demo 2 - Northstar web client' $demoRoot "dotnet run --project '$webProj' --no-build"
}

# Wait for both to listen before opening the browser.
for ($i = 0; $i -lt 60 -and -not ((Test-TcpPort 'localhost' $carrierPort) -and (Test-TcpPort 'localhost' $webPort)); $i++) {
    Start-Sleep -Milliseconds 500
}

if (-not $NoBrowser -and -not $NoWatch) {
    Start-Process "http://localhost:$webPort"
}

Write-Host ''
Write-Host "Demo 2 is running: web client http://localhost:$webPort, mock carrier http://localhost:$carrierPort." -ForegroundColor Green
Write-Host "Press 'Send ship request' in the web client (or S), then 'Naive retry' (T) after the timeout."
