<#
.SYNOPSIS
    Starts the shared local emulators (Service Bus, Cosmos DB and Azurite storage, each only if not already running) for all demos.

.PARAMETER RestartServiceBus
    Restart the Service Bus emulator after you add or change queues/topics/subscriptions in a demo's
    emulator/servicebus-entities.json (the emulator only reads Config.json at start-up).

.PARAMETER TimeoutSeconds
    How long to wait for each emulator to accept connections.
#>
[CmdletBinding()]
param(
    [switch]$RestartServiceBus,
    [int]$TimeoutSeconds = 240
)

$ErrorActionPreference = 'Stop'
$root    = $PSScriptRoot
$compose = Join-Path $root 'docker-compose.yml'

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

function Wait-TcpPort([string]$Name, [string]$HostName, [int]$Port, [int]$Seconds) {
    Write-Host "Waiting for $Name on ${HostName}:$Port " -NoNewline
    $deadline = (Get-Date).AddSeconds($Seconds)
    while ((Get-Date) -lt $deadline) {
        if (Test-TcpPort $HostName $Port) { Write-Host ' ready.' -ForegroundColor Green; return }
        Write-Host '.' -NoNewline
        Start-Sleep -Seconds 2
    }
    Write-Host ''
    throw "$Name did not open port $Port within $Seconds seconds. Check: docker compose -f `"$compose`" logs"
}

# --- Docker -------------------------------------------------------------------------------------
if (-not (Get-Command docker -ErrorAction SilentlyContinue)) {
    throw 'Docker was not found. Install Docker Desktop (Linux containers) - see Demos/EMULATORS.md.'
}
$previous = $ErrorActionPreference
$ErrorActionPreference = 'Continue'
docker info *> $null
$dockerOk = ($LASTEXITCODE -eq 0)
$ErrorActionPreference = $previous
if (-not $dockerOk) { throw 'The Docker daemon is not running. Start Docker Desktop and try again.' }

# --- Service Bus entities -------------------------------------------------------------------------
& (Join-Path $root 'scripts/Update-ServiceBusConfig.ps1')

# --- Start containers -----------------------------------------------------------------------------
function Test-DemoContainer([string]$Name) {
    # True when this folder's own container (from docker-compose.yml) is running.
    $id = docker ps --quiet --filter "name=^$Name$" 2>$null
    return -not [string]::IsNullOrWhiteSpace($id)
}

$profileArgs = @()
& (Join-Path $root 'scripts/Start-Azurite.ps1') -TimeoutSeconds $TimeoutSeconds
$demoServiceBus     = Test-DemoContainer 'idem-servicebus'
$externalServiceBus = (-not $demoServiceBus) -and (Test-TcpPort 'localhost' 5672)
if ($demoServiceBus) {
    Write-Host 'The presentation Service Bus emulator is already running.'
} elseif ($externalServiceBus) {
    Write-Host 'A Service Bus emulator is already listening on port 5672 - not starting the Service Bus containers.'
    Write-Host '  Make sure it uses the presentation Config.json: scripts\Install-ServiceBusConfig.ps1 (see EMULATORS.md).' -ForegroundColor Yellow
} else {
    $profileArgs += @('--profile', 'servicebus')
}
if (Test-DemoContainer 'idem-cosmos') {
    Write-Host 'The presentation Cosmos DB emulator container is already running.'
} elseif (Test-TcpPort 'localhost' 8081) {
    Write-Host 'Cosmos DB emulator already listening on port 8081 (the Windows emulator?) - not starting the Cosmos container.'
} else {
    $profileArgs += @('--profile', 'cosmos')
    Write-Host 'No Cosmos DB emulator on port 8081 - starting the Linux emulator container (HTTP; see EMULATORS.md).'
}

if ($profileArgs.Count -gt 0) {
    docker compose @profileArgs -f $compose up -d
    if ($LASTEXITCODE -ne 0) { throw 'docker compose up failed.' }
} else {
    Write-Host 'All emulators are already running - nothing to start.'
}

if ($RestartServiceBus) {
    if ($externalServiceBus) {
        Write-Host 'The Service Bus emulator was not started by this script, so it was not restarted.' -ForegroundColor Yellow
        Write-Host '  Run: scripts\Install-ServiceBusConfig.ps1 -TargetPath <your Config.json> -RestartContainer <container name>'
    } else {
        Write-Host 'Restarting the Service Bus emulator to load the new entities...'
        docker compose --profile servicebus -f $compose restart servicebus
        if ($LASTEXITCODE -ne 0) { throw 'docker compose restart failed.' }
    }
}

# --- Wait for readiness ---------------------------------------------------------------------------
Wait-TcpPort 'Service Bus emulator' 'localhost' 5672 $TimeoutSeconds
Wait-TcpPort 'Cosmos DB emulator'   'localhost' 8081 $TimeoutSeconds
Wait-TcpPort 'Storage (Azurite)'    'localhost' 10000 $TimeoutSeconds

# The Service Bus emulator opens its AMQP port before it has loaded every entity; its health endpoint is the better signal.
Write-Host 'Checking Service Bus emulator health ' -NoNewline
$healthy  = $false
$deadline = (Get-Date).AddSeconds(90)
while ((Get-Date) -lt $deadline -and -not $healthy) {
    try {
        $response = Invoke-WebRequest -Uri 'http://localhost:5300/health' -UseBasicParsing -TimeoutSec 3
        $healthy  = ($response.StatusCode -eq 200)
    } catch { }
    if (-not $healthy) { Write-Host '.' -NoNewline; Start-Sleep -Seconds 2 }
}
if ($healthy) { Write-Host ' healthy.' -ForegroundColor Green }
else { Write-Host ' no health response (continuing; see EMULATORS.md troubleshooting).' -ForegroundColor Yellow }

Write-Host ''
Write-Host 'Emulators are up:' -ForegroundColor Green
Write-Host '  Service Bus   sb://localhost (AMQP 5672)'
Write-Host '  Cosmos DB     localhost:8081 (Windows emulator: https://localhost:8081/_explorer/index.html)'
Write-Host '  Storage       Azurite on 10000-10002'
