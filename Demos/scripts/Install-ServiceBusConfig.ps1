<#
.SYNOPSIS
    Installs the presentation's Service Bus emulator Config.json into an existing emulator install,
    after backing up the Config.json that is already there. Can also restore the backup afterwards.

.DESCRIPTION
    Use this when you run the Service Bus emulator from your own clone of the installer repo
    (https://github.com/Azure/azure-service-bus-emulator-installer) instead of this folder's docker-compose.yml.
    The emulator only reads its Config.json when it starts, so the emulator is restarted afterwards
    (pass -RestartContainer).

    Install:  1. regenerates Demos\emulators\servicebus\Config.json from the demos' fragments
              2. copies the existing Config.json to Config.json.bak-<timestamp> (same folder; never overwritten)
              3. copies the presentation Config.json over it
    Restore:  copies the newest Config.json.bak-* back over Config.json.

.PARAMETER TargetPath
    The emulator's Config.json. Defaults to the SERVICEBUS_EMULATOR_CONFIG environment variable.
    Typical value: <clone>\ServiceBus-Emulator\Config\Config.json
    e.g. C:\Repos\azure-service-bus-emulator-installer\ServiceBus-Emulator\Config\Config.json

.PARAMETER Restore
    Put back the newest backup instead of installing.

.PARAMETER RestartContainer
    Restart the emulator container afterwards, so it reloads Config.json. Pass the container name
    (check with `docker ps`); the installer repo's container is usually named servicebus-emulator.

.EXAMPLE
    .\Install-ServiceBusConfig.ps1 -TargetPath C:\Repos\azure-service-bus-emulator-installer\ServiceBus-Emulator\Config\Config.json -RestartContainer servicebus-emulator

.EXAMPLE
    .\Install-ServiceBusConfig.ps1 -Restore -RestartContainer servicebus-emulator
#>
[CmdletBinding(SupportsShouldProcess)]
param(
    [string]$TargetPath = $env:SERVICEBUS_EMULATOR_CONFIG,
    [switch]$Restore,
    [string]$RestartContainer
)

$ErrorActionPreference = 'Stop'

$demosRoot  = Split-Path -Path $PSScriptRoot -Parent
$sourcePath = Join-Path $demosRoot 'emulators/servicebus/Config.json'

if ([string]::IsNullOrWhiteSpace($TargetPath)) {
    throw "Specify -TargetPath (the emulator's Config.json, e.g. <clone>\ServiceBus-Emulator\Config\Config.json) or set the SERVICEBUS_EMULATOR_CONFIG environment variable."
}

$targetDir = Split-Path -Path $TargetPath -Parent
if (-not (Test-Path -LiteralPath $targetDir -PathType Container)) {
    throw "Folder not found: $targetDir. Check the path to your emulator clone."
}

if ($Restore) {
    $backup = Get-ChildItem -LiteralPath $targetDir -Filter 'Config.json.bak-*' -File |
        Sort-Object Name -Descending | Select-Object -First 1
    if (-not $backup) { throw "No Config.json.bak-* backup found in $targetDir." }

    if ($PSCmdlet.ShouldProcess($TargetPath, "Restore $($backup.Name)")) {
        Copy-Item -LiteralPath $backup.FullName -Destination $TargetPath -Force
        Write-Host "Restored $($backup.Name) -> $TargetPath" -ForegroundColor Green
    }
}
else {
    & (Join-Path $PSScriptRoot 'Update-ServiceBusConfig.ps1')

    if (Test-Path -LiteralPath $TargetPath -PathType Leaf) {
        $same = (Get-FileHash -LiteralPath $TargetPath).Hash -eq (Get-FileHash -LiteralPath $sourcePath).Hash
        if ($same) {
            Write-Host 'The emulator already uses the presentation Config.json - no backup needed.'
        }
        else {
            $backupPath = "$TargetPath.bak-$(Get-Date -Format 'yyyyMMdd-HHmmss')"
            if ($PSCmdlet.ShouldProcess($TargetPath, "Back up to $backupPath")) {
                Copy-Item -LiteralPath $TargetPath -Destination $backupPath
                Write-Host "Backed up existing config -> $backupPath"
            }
        }
    }
    else {
        Write-Warning "No existing Config.json at $TargetPath - nothing to back up."
    }

    if ($PSCmdlet.ShouldProcess($TargetPath, 'Install presentation Config.json')) {
        Copy-Item -LiteralPath $sourcePath -Destination $TargetPath -Force
        Write-Host "Installed presentation Config.json -> $TargetPath" -ForegroundColor Green
    }
}

if ($RestartContainer) {
    if ($PSCmdlet.ShouldProcess($RestartContainer, 'docker restart')) {
        docker restart $RestartContainer
        if ($LASTEXITCODE -ne 0) { throw "docker restart $RestartContainer failed. Check the container name with: docker ps" }
        Write-Host "Restarted $RestartContainer. Give it a moment to load the new configuration."
    }
}
else {
    Write-Host 'Restart the Service Bus emulator so it reloads Config.json (or re-run with -RestartContainer <name>).' -ForegroundColor Yellow
}
