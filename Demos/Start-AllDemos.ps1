<#
.SYNOPSIS
    Starts the shared emulators and then every demo (each demo's Start-Demo.ps1), so all of them can run
    side by side during the presentation. Each demo uses its own ports, queues and Cosmos database.

.PARAMETER SkipEmulators
    Assume the emulators are already running.

.PARAMETER NoWatch
    Do not open the dashboard/watch windows.
#>
[CmdletBinding()]
param(
    [switch]$SkipEmulators,
    [switch]$NoWatch
)

$ErrorActionPreference = 'Stop'

if (-not $SkipEmulators) {
    & (Join-Path $PSScriptRoot 'Start-Emulators.ps1')
}

$demos = @(Get-ChildItem -Path $PSScriptRoot -Directory |
    Where-Object { Test-Path -LiteralPath (Join-Path $_.FullName 'Start-Demo.ps1') } |
    Sort-Object Name)

if ($demos.Count -eq 0) { throw 'No demos found (looking for Demo*/Start-Demo.ps1).' }

foreach ($demo in $demos) {
    Write-Host ''
    Write-Host "=== Starting $($demo.Name) ===" -ForegroundColor Cyan
    & (Join-Path $demo.FullName 'Start-Demo.ps1') -NoWatch:$NoWatch
}

Write-Host ''
Write-Host "Started $($demos.Count) demo(s). Each opened its own windows; close them when you are done." -ForegroundColor Green
