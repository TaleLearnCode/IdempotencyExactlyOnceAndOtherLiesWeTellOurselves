<#
.SYNOPSIS
    Checks a lab against the running app and prints PASS or FAIL, with the reason.

.DESCRIPTION
    -Lab 0  Your machine: tools, Docker, emulators, and the lab app showing order NS-10482.
    -Lab 1  Reads the order as it is now: you must have reproduced the double reservation and the double label
            (scenario 3 in the web client shows both), and you answer "which step was not idempotent?".
    -Lab 2  Runs scenarios against your code: five messages for one operation, an abandon after commit, a stale
            command. Reserved must end at 1, 1 and 0.
    -Lab 3  Runs a clean send and a carrier stall: exactly one label, and the retry answered Idempotent-Replayed.
    -Lab 4  Seeds the incident, reconciles, plans, repairs twice and reconciles again: one repair record and a
            consistent order.

    Labs 2 to 4 reset the order and send messages, so whatever is on screen is replaced. Start the lab first, for
    example .\Start-Lab.ps1 -Lab 2, and wait until the Function host lists ShipOrder.

.PARAMETER Lab
    The lab to check, 0 to 4.

.PARAMETER Answer
    Lab 1 only: your one-line answer to "which step was not idempotent?". If you leave it out you are asked for it.

.EXAMPLE
    .\Check-Lab.ps1 -Lab 2
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [ValidateRange(0, 4)]
    [int]$Lab,
    [string]$Answer
)

$ErrorActionPreference = 'Stop'
$web = 'http://localhost:7403'
$script:failures = 0
$script:checks = 0

# ---- Output --------------------------------------------------------------------------------------------------------

function Write-Result([bool]$Ok, [string]$Text, [string]$Why) {
    $script:checks++
    if ($Ok) {
        Write-Host '  PASS  ' -ForegroundColor Green -NoNewline
        Write-Host $Text
    } else {
        $script:failures++
        Write-Host '  FAIL  ' -ForegroundColor Red -NoNewline
        Write-Host $Text
        if ($Why) { $Why -split "`n" | ForEach-Object { Write-Host "        $_" -ForegroundColor Yellow } }
    }
}

function Write-Step([string]$Text) { Write-Host "  ....  $Text" -ForegroundColor DarkGray }

function Complete-Check {
    Write-Host ''
    if ($script:failures -eq 0) {
        Write-Host "Lab ${Lab}: PASS" -ForegroundColor Green
        exit 0
    }
    Write-Host "Lab ${Lab}: FAIL ($($script:failures) of $($script:checks) checks failed)" -ForegroundColor Red
    if ($Lab -ge 2 -and -not $script:setupFailed) { Write-Host "Stuck? .\Get-Hint.ps1 -Lab $Lab" -ForegroundColor DarkGray }
    exit 1
}

function Stop-Check([string]$Text, [string]$Why) {
    $script:setupFailed = $true
    Write-Result $false $Text $Why
    Complete-Check
}

# ---- The running app -----------------------------------------------------------------------------------------------

function Test-TcpPort([int]$Port) {
    foreach ($address in '127.0.0.1', '::1') {
        try {
            $client = [System.Net.Sockets.TcpClient]::new()
            $ok = $client.ConnectAsync($address, $Port).Wait(500) -and $client.Connected
            $client.Dispose()
            if ($ok) { return $true }
        } catch { }
    }
    return $false
}

function Invoke-Lab([string]$Method, [string]$Path, [int]$TimeoutSec = 60) {
    Invoke-RestMethod -Method $Method -Uri "$web$Path" -TimeoutSec $TimeoutSec
}

function Get-LabState { Invoke-Lab Get '/api/state' 15 }

function Get-StateKey($State) {
    # Everything that can change while a scenario runs. Reachability flags are left out.
    $copy = $State | Select-Object order, inbox, audit, outbox, repairs, labels
    $copy | ConvertTo-Json -Depth 10 -Compress
}

function Get-ActiveLabels($State) { @($State.labels | Where-Object { $_ -and (-not $_.status -or $_.status -eq 'Active') }) }
function Get-Decisions($State, [string]$Decision) { @($State.audit | Where-Object { $_ -and $_.decision -eq $Decision }) }

function Assert-App([string]$Version) {
    try { $config = Invoke-Lab Get '/api/config' 5 }
    catch {
        Stop-Check 'The lab web client is not answering on http://localhost:7403.' `
            "Start the lab first: .\Start-Lab.ps1 -Lab $Lab"
    }
    if ($config.version -ne $Version) {
        Stop-Check "The running app is $($config.version), but Lab $Lab needs $Version." `
            "Close the three lab windows, then start this lab: .\Start-Lab.ps1 -Lab $Lab"
    }
    if ($Lab -ge 2) {
        $status = Invoke-Lab Get '/api/status' 10
        $down = @()
        if (-not $status.serviceBus)   { $down += 'Service Bus emulator' }
        if (-not $status.cosmos)       { $down += 'Cosmos DB emulator' }
        if (-not $status.functionHost) { $down += 'Function host (port 7401)' }
        if (-not $status.carrier)      { $down += 'mock carrier (port 7402)' }
        if ($down) { Stop-Check "Not reachable: $($down -join ', ')." 'Check the lab windows, or run .\Start-Emulators.ps1.' }
    }
    Write-Result $true "The lab app is running ($Version)."
}

# Resets the order, sends one scenario and waits until the system has finished reacting: first for any change, then for
# at least MinSeconds, then until nothing has changed for 2.5 seconds. Returns the state at the end.
function Invoke-Scenario([string]$Scenario, [int]$MinSeconds, [string]$Description) {
    Write-Step $Description
    try { Invoke-Lab Post '/api/reset' 120 | Out-Null }
    catch { Stop-Check 'Reset failed.' "$($_.Exception.Message)`nIs the lab running? Try pressing R in the web client." }
    $baseline = Get-StateKey (Get-LabState)

    Invoke-Lab Post "/api/send?scenario=$Scenario" 30 | Out-Null
    $started = Get-Date

    # A cold Function host can take a while to take its first message.
    while ((Get-StateKey (Get-LabState)) -eq $baseline) {
        if (((Get-Date) - $started).TotalSeconds -gt 45) {
            Stop-Check "Nothing happened within 45 seconds of sending '$Scenario'." `
                'Is the Function host window showing ShipOrder, with no errors? Is the Service Bus emulator running?'
        }
        Start-Sleep -Milliseconds 500
    }

    $last = $null; $lastChange = Get-Date
    while ($true) {
        $state = Get-LabState
        $key = Get-StateKey $state
        if ($key -ne $last) { $last = $key; $lastChange = Get-Date }
        $elapsed = ((Get-Date) - $started).TotalSeconds
        if ($elapsed -ge $MinSeconds -and ((Get-Date) - $lastChange).TotalSeconds -ge 2.5) { return $state }
        if ($elapsed -gt 60) { return $state }
        Start-Sleep -Milliseconds 400
    }
}

# ---- Lab 0: your machine -------------------------------------------------------------------------------------------

function Test-Lab0 {
    Write-Host 'Tools'
    $dotnet = Get-Command dotnet -ErrorAction SilentlyContinue
    $sdks = if ($dotnet) { @(dotnet --list-sdks 2>$null) } else { @() }
    $sdk10 = $sdks | Where-Object { $_ -match '^(\d+)\.' -and [int]$Matches[1] -ge 10 } | Select-Object -First 1
    Write-Result ([bool]$sdk10) ".NET SDK 10 or later$(if ($sdk10) { ": $(($sdk10 -split ' ')[0])" })" `
        'Install the .NET 10 SDK: https://dotnet.microsoft.com/download/dotnet/10.0'

    $func = Get-Command func -ErrorAction SilentlyContinue
    $funcVersion = if ($func) { (func --version 2>$null | Select-Object -First 1) } else { $null }
    Write-Result ($funcVersion -match '^4\.') "Azure Functions Core Tools v4$(if ($funcVersion) { ": $funcVersion" })" `
        'Install Core Tools v4: https://learn.microsoft.com/azure/azure-functions/functions-run-local'

    Write-Result ($PSVersionTable.PSVersion.Major -ge 7) "PowerShell 7 or later: $($PSVersionTable.PSVersion)" `
        'Run the lab scripts from pwsh (PowerShell 7): https://aka.ms/powershell'

    Write-Result ([bool](Get-Command git -ErrorAction SilentlyContinue)) 'Git' 'Install Git: https://git-scm.com/downloads'

    $docker = Get-Command docker -ErrorAction SilentlyContinue
    $dockerUp = $false
    if ($docker) { docker info --format '{{.OSType}}' 2>$null | Out-Null; $dockerUp = $LASTEXITCODE -eq 0 }
    Write-Result $dockerUp 'Docker is running' `
        $(if ($docker) { 'Start Docker Desktop and wait until it says it is running.' } else { 'Install Docker Desktop: https://www.docker.com/products/docker-desktop/' })

    Write-Host 'Emulators'
    Write-Result (Test-TcpPort 5672) 'Service Bus emulator on port 5672' 'Run .\Start-Emulators.ps1'
    Write-Result (Test-TcpPort 8081) 'Cosmos DB emulator on port 8081' 'Run .\Start-Emulators.ps1 (the first start can take a few minutes)'

    Write-Host 'Lab app'
    try { $config = Invoke-Lab Get '/api/config' 5 } catch { $config = $null }
    if (-not $config) {
        $busy = @(7401, 7402, 7403 | Where-Object { Test-TcpPort $_ })
        if ($busy) {
            Write-Result $false "Port(s) $($busy -join ', ') are in use, but the lab web client is not answering." `
                'Another program is using a lab port. Close it, then run .\Start-Lab.ps1'
        } else {
            Write-Result $false 'The lab app is not running.' 'Run .\Start-Lab.ps1, wait for the browser, then run this check again.'
        }
        return
    }
    $status = Invoke-Lab Get '/api/status' 10
    Write-Result ([bool]$status.functionHost) 'Function host on port 7401' 'Look at the Lab - Function host window for errors.'
    Write-Result ([bool]$status.carrier) 'Mock carrier on port 7402' 'Look at the Lab - Mock carrier window for errors.'
    $state = Get-LabState
    Write-Result ([bool]$state.order -and $state.order.orderId -eq 'NS-10482') 'The web client shows order NS-10482' `
        'Press R (Reset) in the web client, then run this check again. If Reset fails, the Cosmos DB emulator may still be starting.'
}

# ---- Lab 1: break it -----------------------------------------------------------------------------------------------

function Test-Lab1 {
    Assert-App 'v0'
    $state = Get-LabState
    $order = $state.order
    if (-not $order) { Stop-Check 'There is no order yet.' 'Press R (Reset) in the web client.' }

    $labels = @($state.labels | Where-Object { $_ })
    $twice = $order.reserved -gt $order.requested
    Write-Result $twice "The stock was reserved more than once (Requested $($order.requested), Reserved $($order.reserved))" `
        'Reproduce it: press R, then 2 (Send + abandon after reserve) or 3 (Send + carrier stalls).'
    Write-Result ($labels.Count -ge 2) "The carrier created more than one label for one order ($($labels.Count) label(s))" `
        "Reproduce it: press R, then 3 (Send + carrier stalls), wait about 10 seconds, then run this check again.`nReset clears the panels, so run the check straight after scenario 3."
    if ($script:failures -gt 0) { return }

    if (-not $Answer) {
        Write-Host ''
        $Answer = Read-Host 'In one line: which step was not idempotent, and why'
    }
    $answered = $Answer -match 'reserv|stock|inventor|\+=|carrier|label|ship'
    Write-Result $answered "Your answer: $Answer" `
        'Name the step that did the work a second time. Look at which numbers in the panels are too high.'
    if ($answered) {
        Write-Host ''
        Write-Host '  Both were. The reservation (Reserved += 1) ran again on the redelivery, because nothing remembered' -ForegroundColor Cyan
        Write-Host '  the message was already handled. The carrier call ran again with a new request, so the carrier'   -ForegroundColor Cyan
        Write-Host '  could not tell it was a repeat. Service Bus did exactly what it promises: at-least-once delivery.' -ForegroundColor Cyan
    }
}

# ---- Lab 2: identity -----------------------------------------------------------------------------------------------

function Test-Lab2 {
    Assert-App 'v1'

    $s = Invoke-Scenario 'duplicates' 5 'Five messages, one operation (Ship:NS-10482:v3)...'
    $accepted = (Get-Decisions $s 'ACCEPTED').Count
    $duplicates = (Get-Decisions $s 'DUPLICATE').Count
    $why = if (@($s.audit | Where-Object { $_ }).Count -eq 0) {
        "No decisions were recorded. The handler still reserves directly (TODO 2.4), or the decision is not committed`nwith its inbox record and audit entry (TODO 2.3)."
    } elseif (@($s.inbox | Where-Object { $_ }).Count -eq 0) {
        'The decision is not written with an inbox record (TODO 2.3).'
    } elseif ($duplicates -eq 0) {
        'The handler never recognised a repeat. Look for the inbox record before deciding (TODO 2.1).'
    } else { 'Every message after the first must be a DUPLICATE that changes nothing.' }
    Write-Result ($s.order.reserved -eq 1 -and $accepted -eq 1 -and $duplicates -eq 4) `
        "Five messages for one operation: Reserved $($s.order.reserved) (expected 1), $accepted ACCEPTED, $duplicates DUPLICATE (expected 1 and 4)" $why

    $s = Invoke-Scenario 'abandon' 5 'Abandon after commit, so Service Bus redelivers...'
    Write-Result ($s.order.reserved -eq 1 -and $s.order.version -eq 4) `
        "Redelivery after commit: Reserved $($s.order.reserved) (expected 1), order v$($s.order.version) (expected v4)" `
        'The redelivered message must be recognised by its operation ID (TODO 2.1), and the first decision must have been committed with its inbox record (TODO 2.3).'

    $s = Invoke-Scenario 'stale' 4 'A stale command (Ship:NS-10482:v2, expected version 2)...'
    $rejected = (Get-Decisions $s 'REJECTED_STALE').Count
    Write-Result ($s.order.reserved -eq 0 -and $s.order.version -eq 3 -and $rejected -eq 1) `
        "Stale command: Reserved $($s.order.reserved) (expected 0), order v$($s.order.version) (expected v3), REJECTED_STALE $rejected (expected 1)" `
        'Compare the command''s expected version with the order''s version before deciding (TODO 2.2).'
}

# ---- Lab 3: outbox -------------------------------------------------------------------------------------------------

function Test-Lab3 {
    Assert-App 'v2'

    $s = Invoke-Scenario 'clean' 4 'A clean send...'
    $active = Get-ActiveLabels $s
    $outbox = @($s.outbox | Where-Object { $_ })
    $why = if ($outbox.Count -eq 0) {
        "There is no outbox record, so the relay has nothing to publish. Create it in the same batch as the decision (TODO 3.1)."
    } elseif ($outbox[0].status -ne 'Published') { "The outbox record is still $($outbox[0].status). Look at the Function host window for relay errors." }
    else { 'Expected exactly one active label.' }
    Write-Result ($active.Count -eq 1 -and $outbox.Count -eq 1 -and $outbox[0].status -eq 'Published') `
        "Clean send: $($active.Count) label(s) (expected 1), outbox $(if ($outbox) { $outbox[0].status } else { 'missing' }) (expected Published)" $why
    if ($outbox.Count -eq 0) { return }

    $s = Invoke-Scenario 'stall' 9 'The carrier creates the label, then answers too late...'
    $active = Get-ActiveLabels $s
    $record = @($s.outbox | Where-Object { $_ })[0]
    $keys = @($s.labels | ForEach-Object { if ($_.idempotencyKey) { $_.idempotencyKey } else { '(none)' } }) -join ', '
    Write-Result ($active.Count -eq 1) "Carrier stall: $($active.Count) label(s) (expected 1)" `
        "The relay's retry looked like a new request to the carrier. Send an Idempotency-Key that is the same on every attempt (TODO 3.2).`nKeys the carrier saw: $keys"
    Write-Result ($record.attempts -ge 2 -and $record.replayed -eq $true) `
        "The retry was answered Idempotent-Replayed (attempts $($record.attempts), replayed $([bool]$record.replayed))" `
        'The second attempt must carry the same key as the first, so the carrier returns the original label (TODO 3.2).'
}

# ---- Lab 4: recovery -----------------------------------------------------------------------------------------------

# Lab 4 actions answer with a result object; an error (for example 409 "no plan yet") becomes Status Error with its message.
function Invoke-Recovery([string]$Path) {
    try { Invoke-Lab Post $Path 60 }
    catch {
        $message = $_.ErrorDetails.Message
        try { $body = $message | ConvertFrom-Json; $message = if ($body.error) { $body.error } elseif ($body.detail) { $body.detail } else { $message } } catch { }
        [pscustomobject]@{ status = 'Error'; message = $(if ($message) { $message } else { $_.Exception.Message }) }
    }
}

function Test-Lab4 {
    Assert-App 'v3'

    Write-Step 'Seeding the incident (order v7, Reserved 2, labels L-901 and L-902)...'
    Invoke-Lab Post '/api/incident' 120 | Out-Null

    $first = Invoke-Recovery '/api/reconcile'
    Write-Result ($first.status -eq 'MISMATCH') "Reconcile before the repair: $($first.status) (expected MISMATCH)" 'The incident was not seeded. Try pressing I in the web client.'

    $plan = Invoke-Recovery '/api/plan'
    $cancel = @($plan.cancelLabelIds) -join ','
    Write-Result ($plan.releaseUnits -eq 1 -and $plan.preserveLabelId -eq 'L-901' -and $cancel -eq 'L-902') `
        "Plan: release $($plan.releaseUnits) unit(s), keep $(if ($plan.preserveLabelId) { $plan.preserveLabelId } else { 'nothing' }), cancel $(if ($cancel) { $cancel } else { 'nothing' }) (expected 1, L-901, L-902)" `
        'Work out the units to release (Reserved minus Requested), the label to keep (the first active one) and the labels to cancel (the rest) (TODO 4.1).'

    $r1 = Invoke-Recovery '/api/repair'
    Write-Result ($r1.status -eq 'Completed') "First repair: $($r1.status) (expected Completed)" $r1.message

    $r2 = Invoke-Recovery '/api/repair'
    Write-Result ($r2.status -eq 'Duplicate') "Same repair again: $($r2.status) (expected Duplicate)" `
        'A repair that is already recorded must not run again. Look for the repair record by its RepairId first (TODO 4.2), and write that record in the same batch as the order (TODO 4.4).'

    Start-Sleep -Milliseconds 500
    $last = Invoke-Recovery '/api/reconcile'
    $s = Get-LabState
    $repairs = @($s.repairs | Where-Object { $_ })
    $l901 = @($s.labels | Where-Object labelId -eq 'L-901')[0]
    $l902 = @($s.labels | Where-Object labelId -eq 'L-902')[0]
    Write-Result ($repairs.Count -eq 1 -and $repairs[0].status -eq 'Completed') `
        "Repair records: $($repairs.Count)$(if ($repairs) { " ($($repairs[0].status))" }) (expected 1, Completed)" `
        'Write the repair record in the same batch as the order change, then mark it Completed after the carrier side (TODO 4.4).'
    Write-Result ($last.status -eq 'CONSISTENT' -and $s.order.reserved -eq 1 -and $l901.status -eq 'Active' -and $l902.status -eq 'Cancelled') `
        "After the repair: $($last.status), Reserved $($s.order.reserved), L-901 $($l901.status), L-902 $($l902.status) (expected CONSISTENT, 1, Active, Cancelled)" `
        'Reserved must drop by exactly one, once, and only the duplicate label may be cancelled.'
}

# ---- Run -----------------------------------------------------------------------------------------------------------

Write-Host "Checking Lab $Lab" -ForegroundColor Cyan
switch ($Lab) {
    0 { Test-Lab0 }
    1 { Test-Lab1 }
    2 { Test-Lab2 }
    3 { Test-Lab3 }
    4 { Test-Lab4 }
}
Complete-Check
