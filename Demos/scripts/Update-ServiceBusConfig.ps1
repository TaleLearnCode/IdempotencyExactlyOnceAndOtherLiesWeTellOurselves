<#
.SYNOPSIS
    Regenerates emulators/servicebus/Config.json from every demo's emulator/servicebus-entities.json.

.DESCRIPTION
    The Service Bus emulator has no management plane: queues, topics and subscriptions exist only if they
    are listed in Config.json when the emulator starts. To keep each demo independent, every demo owns a
    small fragment file (Demo*/emulator/servicebus-entities.json) that lists ITS entities. This script
    merges all fragments into the one Config.json the shared emulator mounts.

    Edit the fragments, not Config.json: Config.json is overwritten each time this script runs.
    Entity names must be unique across all demos (prefix them: demo1-..., demo2-...).

.EXAMPLE
    ./Update-ServiceBusConfig.ps1            # merge and write Config.json
    ./Update-ServiceBusConfig.ps1 -WhatIf    # show what would be written
#>
[CmdletBinding(SupportsShouldProcess)]
param(
    [string]$NamespaceName = 'sbemulatorns'
)

$ErrorActionPreference = 'Stop'

$demosRoot = Split-Path -Path $PSScriptRoot -Parent
$outPath   = Join-Path $demosRoot 'emulators/servicebus/Config.json'

$fragments = @(Get-ChildItem -Path $demosRoot -Directory |
    ForEach-Object { Join-Path $_.FullName 'emulator/servicebus-entities.json' } |
    Where-Object { Test-Path -LiteralPath $_ } |
    Sort-Object)

$queues = New-Object System.Collections.Generic.List[object]
$topics = New-Object System.Collections.Generic.List[object]
$seen   = @{}

foreach ($fragment in $fragments) {
    Write-Verbose "Reading $fragment"
    $json = Get-Content -LiteralPath $fragment -Raw | ConvertFrom-Json

    foreach ($queue in @($json.Queues)) {
        if ($null -eq $queue) { continue }
        if ($seen.ContainsKey($queue.Name)) { throw "Duplicate entity name '$($queue.Name)' in $fragment (already defined in $($seen[$queue.Name]))." }
        $seen[$queue.Name] = $fragment
        $queues.Add($queue)
    }

    foreach ($topic in @($json.Topics)) {
        if ($null -eq $topic) { continue }
        if ($seen.ContainsKey($topic.Name)) { throw "Duplicate entity name '$($topic.Name)' in $fragment (already defined in $($seen[$topic.Name]))." }
        $seen[$topic.Name] = $fragment
        $topics.Add($topic)
    }
}

$config = [ordered]@{
    UserConfig = [ordered]@{
        Namespaces = @(
            [ordered]@{
                Name   = $NamespaceName
                Queues = $queues.ToArray()
                Topics = $topics.ToArray()
            }
        )
        Logging = [ordered]@{ Type = 'File' }
    }
}

$text = $config | ConvertTo-Json -Depth 20

if ($PSCmdlet.ShouldProcess($outPath, "Write $($queues.Count) queue(s) and $($topics.Count) topic(s) from $($fragments.Count) demo fragment(s)")) {
    # UTF-8 without BOM.
    [System.IO.File]::WriteAllText($outPath, $text + [Environment]::NewLine, (New-Object System.Text.UTF8Encoding($false)))
    Write-Host "Service Bus config written: $($queues.Count) queue(s), $($topics.Count) topic(s) from $($fragments.Count) demo(s)."
}
