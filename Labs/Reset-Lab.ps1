<#
.SYNOPSIS
    Puts the lab back to a clean start, without restarting anything.

.DESCRIPTION
    Asks the running lab web client to reset: it removes leftover messages from the lab queue, deletes every document
    stored for order NS-10482 (order, inbox, outbox, audit, repair records), seeds the order again (version 3,
    Requested 1, Reserved 0) and clears the carrier's labels. The same as pressing R in the web client.

    With -Incident (Lab 4 only), it seeds the damage instead: order version 7 with Reserved 2, and two active labels.

.PARAMETER Incident
    Seed the Lab 4 incident instead of a clean order. Needs the Lab 4 app (v3).

.EXAMPLE
    .\Reset-Lab.ps1
#>
[CmdletBinding()]
param([switch]$Incident)

$ErrorActionPreference = 'Stop'
function Stop-Reset([string]$Message) { Write-Host $Message -ForegroundColor Red; exit 1 }
$web = 'http://localhost:7403'

try { $config = Invoke-RestMethod "$web/api/config" -TimeoutSec 5 }
catch { Stop-Reset 'The lab web client is not answering on http://localhost:7403. Start the lab first, for example .\Start-Lab.ps1 -Lab 2' }

if ($Incident -and $config.version -ne 'v3') {
    Stop-Reset "The incident is part of Lab 4, but the running app is $($config.version). Start it with .\Start-Lab.ps1 -Lab 4"
}

$path = if ($Incident) { '/api/incident' } else { '/api/reset' }
try { Invoke-RestMethod -Method Post "$web$path" -TimeoutSec 120 | Out-Null }
catch { Stop-Reset "Reset failed: $($_.ErrorDetails.Message) $($_.Exception.Message) Are the emulators and the carrier running?" }

if ($Incident) {
    Write-Host 'Incident seeded: order NS-10482 v7, Requested 1, Reserved 2; the carrier holds L-901 and L-902.' -ForegroundColor Yellow
} else {
    Write-Host "Reset: order NS-10482 is back to Requested 1, Reserved 0 ($($config.version)); no labels at the carrier." -ForegroundColor Green
}
