<#
.SYNOPSIS
    Pre-work: downloads everything the labs need, so nothing is downloaded in the room.

.DESCRIPTION
    1. Checks that the tools are installed and Docker is running.
    2. Pulls the emulator images (Service Bus, its SQL Server, Cosmos DB, Azurite). Several GB the first time.
    3. Restores the NuGet packages and builds every lab folder (each lab's start and solution).

    Safe to run again: anything already downloaded is skipped. It does not start the emulators; the smoke test in
    Lab0-Prerequisites\README.md does that.

.PARAMETER SkipImages
    Do not pull the container images.

.PARAMETER OfflineKit
    The folder or drive of the facilitator's offline kit (USB stick). The images are loaded from its images\ folder
    and the NuGet packages copied from its nuget\ folder, so nothing is downloaded.

.EXAMPLE
    .\Lab0-Prerequisites\Prepare-Lab.ps1

.EXAMPLE
    .\Lab0-Prerequisites\Prepare-Lab.ps1 -OfflineKit E:\
#>
[CmdletBinding()]
param(
    [switch]$SkipImages,
    [string]$OfflineKit
)

$ErrorActionPreference = 'Stop'
$labsRoot = Split-Path $PSScriptRoot -Parent
$problems = @()

function Write-Ok([string]$Text) { Write-Host '  ok    ' -ForegroundColor Green -NoNewline; Write-Host $Text }
function Write-Bad([string]$Text, [string]$Fix) {
    Write-Host '  FAIL  ' -ForegroundColor Red -NoNewline; Write-Host $Text
    Write-Host "        $Fix" -ForegroundColor Yellow
    $script:problems += $Text
}

# ---- 1. Tools ------------------------------------------------------------------------------------------------------
Write-Host '1. Tools' -ForegroundColor Cyan
if ($PSVersionTable.PSVersion.Major -ge 7) { Write-Ok "PowerShell $($PSVersionTable.PSVersion)" }
else { Write-Bad "PowerShell $($PSVersionTable.PSVersion)" 'Run this from PowerShell 7 (pwsh): https://aka.ms/powershell' }

$sdk = if (Get-Command dotnet -ErrorAction SilentlyContinue) {
    dotnet --list-sdks 2>$null | Where-Object { $_ -match '^(\d+)\.' -and [int]$Matches[1] -ge 10 } | Select-Object -First 1
}
if ($sdk) { Write-Ok ".NET SDK $(($sdk -split ' ')[0])" }
else { Write-Bad '.NET 10 SDK not found' 'Install it: https://dotnet.microsoft.com/download/dotnet/10.0' }

$func = if (Get-Command func -ErrorAction SilentlyContinue) { func --version 2>$null | Select-Object -First 1 }
if ($func -match '^4\.') { Write-Ok "Azure Functions Core Tools $func" }
else { Write-Bad 'Azure Functions Core Tools v4 not found' 'Install it: https://learn.microsoft.com/azure/azure-functions/functions-run-local' }

$dockerUp = $false
if (Get-Command docker -ErrorAction SilentlyContinue) {
    docker info --format '{{.OSType}}' 2>$null | Out-Null
    $dockerUp = $LASTEXITCODE -eq 0
    if ($dockerUp) { Write-Ok 'Docker is running' } else { Write-Bad 'Docker is installed but not running' 'Start Docker Desktop, wait until it says it is running, then run this again.' }
} else {
    Write-Bad 'Docker not found' 'Install Docker Desktop: https://www.docker.com/products/docker-desktop/'
}

# NuGet package paths add about 150 characters, and Windows stops at 260 unless long paths are enabled.
if ($IsWindows -and $labsRoot.Length -gt 80) {
    Write-Bad "The Labs folder path is long ($($labsRoot.Length) characters): $labsRoot" `
        'Builds can fail with "file not found" errors. Move the repository to a short path such as C:\labs and run this again.'
}

if ($OfflineKit) {
    $OfflineKit = (Resolve-Path $OfflineKit).Path
    if (-not (Test-Path (Join-Path $OfflineKit 'nuget'))) {
        Write-Bad "No nuget folder in $OfflineKit" 'Point -OfflineKit at the root of the offline kit (the folder with README.txt).'
    }
}

if ($problems) {
    Write-Host ''
    Write-Host 'Fix the items above, open a new terminal, and run this script again.' -ForegroundColor Red
    exit 1
}

# ---- 2. Images -----------------------------------------------------------------------------------------------------
Write-Host '2. Emulator images (several GB the first time)' -ForegroundColor Cyan
if ($SkipImages) {
    Write-Host '  skipped (-SkipImages)'
} elseif ($OfflineKit) {
    $tars = @(Get-ChildItem (Join-Path $OfflineKit 'images') -Filter *.tar -ErrorAction SilentlyContinue)
    if ($tars.Count -eq 0) { Write-Bad 'No images in the offline kit' 'Ask the facilitator for a kit with an images folder, or run without -OfflineKit on a good connection.' }
    foreach ($tar in $tars) {
        docker load -i $tar.FullName | Out-Null
        if ($LASTEXITCODE -eq 0) { Write-Ok "Loaded $($tar.Name)" } else { Write-Bad "Could not load $($tar.Name)" 'Check that Docker Desktop is running and has free disk space.' }
    }
} else {
    docker compose -f (Join-Path $labsRoot 'docker-compose.yml') --profile servicebus --profile cosmos --profile azurite pull
    if ($LASTEXITCODE -ne 0) { Write-Bad 'docker compose pull failed' 'Check your internet connection and that Docker Desktop is running, then run this again.' }
    else { Write-Ok 'Images downloaded' }
}

# ---- 3. Build ------------------------------------------------------------------------------------------------------
Write-Host '3. NuGet packages and builds' -ForegroundColor Cyan
$solutions = Get-ChildItem $labsRoot -Directory -Filter 'Lab*-*' |
    ForEach-Object { Get-ChildItem $_.FullName -Directory } |
    ForEach-Object { Join-Path $_.FullName 'Northstar.Labs.slnx' } |
    Where-Object { Test-Path $_ }
$restoreArgs = @()
if ($OfflineKit) {
    # The kit's nuget folder has the same layout as the NuGet package cache: copy it in, then restore from the kit only.
    $cache = if ($env:NUGET_PACKAGES) { $env:NUGET_PACKAGES } else { Join-Path $HOME '.nuget/packages' }
    New-Item -ItemType Directory -Force -Path $cache | Out-Null
    # Copy only the package versions the cache does not have yet: one already there may be in use by a build.
    $copied = 0
    foreach ($package in Get-ChildItem (Join-Path $OfflineKit 'nuget') -Directory) {
        foreach ($version in Get-ChildItem $package.FullName -Directory) {
            $target = Join-Path $cache "$($package.Name)/$($version.Name)"
            if (Test-Path $target) { continue }
            New-Item -ItemType Directory -Force -Path (Split-Path $target -Parent) | Out-Null
            Copy-Item $version.FullName $target -Recurse
            $copied++
        }
    }
    Write-Ok "$copied package(s) copied from the offline kit to $cache"
    $restoreArgs = @("-p:RestoreSources=$(Join-Path $OfflineKit 'nuget')")
}
foreach ($sln in $solutions) {
    $name = (Split-Path $sln -Parent).Substring($labsRoot.Length).TrimStart('\', '/')
    $output = dotnet build $sln --nologo -v quiet @restoreArgs 2>&1
    if ($LASTEXITCODE -eq 0) { Write-Ok "$name builds" }
    else {
        Write-Bad "$name does not build" 'See the errors below. A network error means a NuGet package could not be downloaded.'
        $output | Select-String ': error ' | Select-Object -First 5 | ForEach-Object { Write-Host "        $($_.Line.Trim())" -ForegroundColor Red }
    }
}

Write-Host ''
if ($problems) {
    Write-Host "Not ready: $($problems.Count) problem(s) above. Fix them and run this again." -ForegroundColor Red
    exit 1
}
Write-Host 'Everything is downloaded. Next: the smoke test (step 5 in Lab0-Prerequisites\README.md).' -ForegroundColor Green
