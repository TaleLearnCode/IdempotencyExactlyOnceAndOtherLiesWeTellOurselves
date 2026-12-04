<#
.SYNOPSIS
    Facilitator script: builds the offline kit (USB stick contents) for a venue with bad Wi-Fi.

.DESCRIPTION
    Writes into -Output:

      images\*.tar         the emulator container images (docker save), several GB
      nuget\               every NuGet package the lab folders need, as a local package source
      repo\                a copy of the Labs folder (no bin/obj), so an attendee can start without git
      installers\          (empty) put the tool installers here yourself; see README.txt for the list
      README.txt           what is on the stick and how to use it

    An attendee uses it with:   .\Lab0-Prerequisites\Prepare-Lab.ps1 -OfflineKit E:\
    That loads the images into Docker and restores the packages from the stick instead of the internet.

.PARAMETER Output
    The kit folder, for example the root of the USB stick. Created if missing.

.PARAMETER SkipImages
    Do not export the container images (they are the slow, big part).

.EXAMPLE
    .\scripts\New-OfflineKit.ps1 -Output E:\
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [string]$Output,
    [switch]$SkipImages
)

$ErrorActionPreference = 'Stop'
$labsRoot = Split-Path $PSScriptRoot -Parent
New-Item -ItemType Directory -Force -Path $Output | Out-Null
$Output = (Resolve-Path $Output).Path

# The images docker-compose.yml uses, read from the file so the kit never drifts from it.
$images = Select-String (Join-Path $labsRoot 'docker-compose.yml') -Pattern '^\s*image:\s*(\S+)' |
    ForEach-Object { $_.Matches[0].Groups[1].Value } | Sort-Object -Unique

# ---- 1. Images -----------------------------------------------------------------------------------------------------
if (-not $SkipImages) {
    Write-Host '1. Container images' -ForegroundColor Cyan
    $imageDir = Join-Path $Output 'images'
    New-Item -ItemType Directory -Force -Path $imageDir | Out-Null
    foreach ($image in $images) {
        docker image inspect $image *> $null
        if ($LASTEXITCODE -ne 0) {
            Write-Host "  pulling $image"
            docker pull $image | Out-Null
            if ($LASTEXITCODE -ne 0) { throw "Could not pull $image." }
        }
        $file = Join-Path $imageDir (($image -replace '[/:]', '_') + '.tar')
        Write-Host "  saving  $image"
        docker save -o $file $image
        if ($LASTEXITCODE -ne 0) { throw "docker save failed for $image." }
    }
} else {
    Write-Host '1. Container images: skipped (-SkipImages)'
}

# ---- 2. NuGet packages ---------------------------------------------------------------------------------------------
# Restoring into an empty folder with --packages produces the hierarchical layout (id/version/*.nupkg), which NuGet
# also accepts as a package source. A build is needed as well as a restore: the Functions SDK restores its extensions
# project during the build.
Write-Host '2. NuGet packages' -ForegroundColor Cyan
$nugetDir = Join-Path $Output 'nuget'
New-Item -ItemType Directory -Force -Path $nugetDir | Out-Null
$solutions = Get-ChildItem $labsRoot -Directory -Filter 'Lab*-*' |
    ForEach-Object { Get-ChildItem $_.FullName -Directory } |
    ForEach-Object { Join-Path $_.FullName 'Northstar.Labs.slnx' } | Where-Object { Test-Path $_ }
$previous = $env:NUGET_PACKAGES
try {
    $env:NUGET_PACKAGES = $nugetDir
    foreach ($sln in $solutions) {
        Write-Host "  $($sln.Substring($labsRoot.Length + 1))"
        $out = dotnet build $sln --nologo -v quiet --no-incremental 2>&1
        if ($LASTEXITCODE -ne 0) { $out | Select-String ': error ' | Select-Object -First 5 | ForEach-Object { Write-Host "    $($_.Line.Trim())" -ForegroundColor Red }; throw "Build failed: $sln" }
    }
} finally { $env:NUGET_PACKAGES = $previous }
# Point the lab folders back at the normal package folder, so they don't depend on the kit.
foreach ($sln in $solutions) { dotnet restore $sln --nologo -v quiet *> $null }
$count = @(Get-ChildItem $nugetDir -Recurse -Filter *.nupkg).Count
Write-Host "  $count packages"

# ---- 3. Repo copy --------------------------------------------------------------------------------------------------
Write-Host '3. Labs folder' -ForegroundColor Cyan
$repoDir = Join-Path $Output 'repo\Labs'
if (Test-Path $repoDir) { Remove-Item $repoDir -Recurse -Force }
New-Item -ItemType Directory -Force -Path $repoDir | Out-Null
Get-ChildItem $labsRoot -Recurse -File | Where-Object {
    $rel = $_.FullName.Substring($labsRoot.Length + 1)
    -not (($rel -split '[\\/]') | Where-Object { $_ -in 'bin', 'obj', '.vs', '.azurite' }) -and
        $_.Name -notin 'appsettings.local.json', '.hint-progress.json'
} | ForEach-Object {
    $target = Join-Path $repoDir $_.FullName.Substring($labsRoot.Length + 1)
    New-Item -ItemType Directory -Force -Path (Split-Path $target -Parent) | Out-Null
    Copy-Item $_.FullName $target
}

# ---- 4. README -----------------------------------------------------------------------------------------------------
New-Item -ItemType Directory -Force -Path (Join-Path $Output 'installers') | Out-Null
$readme = @"
Idempotency hands-on labs: offline kit
Built $(Get-Date -Format 'yyyy-MM-dd') from $labsRoot

images\       container images for the emulators: $($images -join ', ')
nuget\        $count NuGet packages, used as a local package source
repo\Labs\    the Labs folder (copy it to your disk, do not run it from the stick)
installers\   the tool installers, if the facilitator added them

To use it, in PowerShell 7:
  1. Install the tools from installers\ if you need them (list below).
  2. Copy repo\Labs to your disk, for example C:\labs\Labs, and cd into it.
  3. Run:   .\Lab0-Prerequisites\Prepare-Lab.ps1 -OfflineKit <this drive or folder>
     It loads the images into Docker and builds every lab from the packages on the stick.
  4. Continue with step 5 (smoke test) of Lab0-Prerequisites\README.md.

Installers to put in installers\ (Windows x64):
  Docker Desktop                  https://www.docker.com/products/docker-desktop/
  .NET 10 SDK                     https://dotnet.microsoft.com/download/dotnet/10.0
  Azure Functions Core Tools v4   https://github.com/Azure/azure-functions-core-tools/releases
  PowerShell 7                    https://github.com/PowerShell/PowerShell/releases
  Git                             https://git-scm.com/downloads
  Visual Studio Code              https://code.visualstudio.com/
"@
Set-Content (Join-Path $Output 'README.txt') $readme -Encoding utf8

Write-Host ''
Write-Host "Offline kit written to $Output" -ForegroundColor Green
Write-Host 'Add the installers to installers\ yourself (see README.txt), then test the kit on a second machine.'
