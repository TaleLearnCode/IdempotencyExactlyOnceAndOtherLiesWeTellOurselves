<#
.SYNOPSIS
    Makes sure a storage emulator (Azurite) is listening on port 10000, starting one if it is not.

.DESCRIPTION
    Azure Functions needs storage for AzureWebJobsStorage ("UseDevelopmentStorage=true").
    1. If something already listens on port 10000, nothing is started.
    2. Otherwise, if the `azurite` command is installed (npm install -g azurite), it is started in a
       minimized window, with its data kept under Demos\.azurite (git-ignored).
    3. Otherwise the Azurite Docker container from docker-compose.yml is started.

    Safe to run repeatedly. Called by Start-Emulators.ps1 and by every demo's Start-Demo.ps1.

.PARAMETER TimeoutSeconds
    How long to wait for port 10000 to open.
#>
[CmdletBinding()]
param(
    [int]$TimeoutSeconds = 60
)

$ErrorActionPreference = 'Stop'
$demosRoot = Split-Path -Path $PSScriptRoot -Parent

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

if (Test-TcpPort 'localhost' 10000) {
    Write-Host 'Storage emulator (Azurite) is already running on port 10000.'
    return
}

$local = Get-Command azurite -ErrorAction SilentlyContinue
if ($local) {
    $dataDir = Join-Path $demosRoot '.azurite'
    New-Item -ItemType Directory -Path $dataDir -Force | Out-Null
    Write-Host "Starting local Azurite (data in $dataDir)..."
    $shell   = if (Get-Command pwsh -ErrorAction SilentlyContinue) { 'pwsh' } else { 'powershell' }
    $command = "`$Host.UI.RawUI.WindowTitle = 'Azurite'; azurite --silent --loose --location '$dataDir'"
    Start-Process -FilePath $shell -WindowStyle Minimized -ArgumentList @('-NoProfile', '-Command', "`"$command`"")
}
elseif (Get-Command docker -ErrorAction SilentlyContinue) {
    Write-Host 'No local azurite found - starting the Azurite container...'
    docker compose --profile azurite -f (Join-Path $demosRoot 'docker-compose.yml') up -d azurite
    if ($LASTEXITCODE -ne 0) { throw 'Could not start the Azurite container (is Docker Desktop running?).' }
}
else {
    throw 'No storage emulator is running, and neither azurite (npm install -g azurite) nor Docker was found. See Demos/EMULATORS.md.'
}

Write-Host 'Waiting for Azurite on localhost:10000 ' -NoNewline
$deadline = (Get-Date).AddSeconds($TimeoutSeconds)
while ((Get-Date) -lt $deadline) {
    if (Test-TcpPort 'localhost' 10000) { Write-Host ' ready.' -ForegroundColor Green; return }
    Write-Host '.' -NoNewline
    Start-Sleep -Seconds 1
}
Write-Host ''
throw "Azurite did not open port 10000 within $TimeoutSeconds seconds."
