<#
.SYNOPSIS
    Maintainer script: generates the per-lab start and solution folders from the canonical versions in src\.

.DESCRIPTION
    src\v0 to src\v3 are the canonical code. Each lab folder is generated from one of them:

      Lab1-BreakIt\start        copy of src\v0 (Lab 1 has no edits, so there is no solution folder)
      Lab2-Identity\solution    src\v1 with the Lab 2 LAB: markers removed
      Lab2-Identity\start       src\v1 with each Lab 2 region replaced by a TODO and its starter code
      Lab3-Outbox\...           the same, from src\v2 and the Lab 3 regions
      Lab4-Reconcile\...        the same, from src\v3 and the Lab 4 regions

    It also writes LabN\hints\solution.diff (what Get-Hint.ps1 shows as its last hint).

    Marker format, in .cs files:

      // LAB: begin <lab>.<step> <title>
      ...solution code...
      // LAB: start                 (optional)
      //> starter code              (uncommented in start, dropped in solution)
      // LAB: end

    The generated folders are overwritten. Never edit them by hand: fix src\vN and run this again.

.PARAMETER Lab
    Generate only these labs (1 to 4). Default: all.

.PARAMETER Build
    Build every generated folder afterwards and fail on a build error.

.EXAMPLE
    .\scripts\New-LabFolders.ps1 -Build
#>
[CmdletBinding()]
param(
    [ValidateRange(1, 4)]
    [int[]]$Lab = @(1, 2, 3, 4),
    [switch]$Build
)

$ErrorActionPreference = 'Stop'
$labsRoot = Split-Path $PSScriptRoot -Parent
$srcRoot  = Join-Path $labsRoot 'src'

$labs = @{
    1 = @{ Folder = 'Lab1-BreakIt';   Version = 'v0' }
    2 = @{ Folder = 'Lab2-Identity';  Version = 'v1' }
    3 = @{ Folder = 'Lab3-Outbox';    Version = 'v2' }
    4 = @{ Folder = 'Lab4-Reconcile'; Version = 'v3' }
}

$beginPattern   = '^(\s*)// LAB: begin (\S+)\s*(.*)$'
$startPattern   = '^\s*// LAB: start\s*$'
$endPattern     = '^\s*// LAB: end\s*$'
$starterPattern = '^(\s*)//> ?(.*)$'

function Copy-AppFolder([string]$From, [string]$To) {
    # An editor's background build can hold a file for a moment, so retry before giving up.
    for ($try = 1; Test-Path $To; $try++) {
        try { Remove-Item $To -Recurse -Force -ErrorAction Stop }
        catch {
            if ($try -ge 8) { throw "Could not delete $To (in use?). Close anything using it and run this again. $($_.Exception.Message)" }
            Start-Sleep -Seconds 2
        }
    }
    New-Item -ItemType Directory -Path $To | Out-Null
    $fromFull = (Resolve-Path $From).Path
    Get-ChildItem $fromFull -Recurse -File | Where-Object {
        $relative = $_.FullName.Substring($fromFull.Length + 1)
        $parts = $relative -split '[\\/]'
        -not ($parts | Where-Object { $_ -in 'bin', 'obj', '.vs' }) -and $_.Name -ne 'appsettings.local.json'
    } | ForEach-Object {
        $relative = $_.FullName.Substring($fromFull.Length + 1)
        $target = Join-Path $To $relative
        $dir = Split-Path $target -Parent
        if (-not (Test-Path $dir)) { New-Item -ItemType Directory -Path $dir | Out-Null }
        Copy-Item $_.FullName $target
    }
}

# Resolves the LAB: regions of one lab in one file. Mode 'solution' keeps the solution code; mode 'start' puts a TODO
# and the starter code in its place. Returns $null when the file has no region for this lab.
function Convert-LabRegions([string]$Path, [int]$LabNumber, [string]$Mode) {
    $text = [System.IO.File]::ReadAllText($Path)
    $newline = if ($text.Contains("`r`n")) { "`r`n" } else { "`n" }
    $lines = $text -split '\r?\n'
    $out = [System.Collections.Generic.List[string]]::new()
    $changed = $false

    for ($i = 0; $i -lt $lines.Count; $i++) {
        $m = [regex]::Match($lines[$i], $beginPattern)
        if (-not $m.Success -or ($m.Groups[2].Value -split '\.')[0] -ne "$LabNumber") {
            $out.Add($lines[$i]); continue
        }

        $changed = $true
        $indent, $step, $title = $m.Groups[1].Value, $m.Groups[2].Value, $m.Groups[3].Value
        $solution = [System.Collections.Generic.List[string]]::new()
        $starter  = [System.Collections.Generic.List[string]]::new()
        $inStarter = $false
        for ($i++; ; $i++) {
            if ($i -ge $lines.Count) { throw "${Path}: LAB region $step has no '// LAB: end'." }
            $line = $lines[$i]
            if ($line -match $endPattern) { break }
            if ($line -match $beginPattern) { throw "${Path}: LAB region $step is not closed before the next region." }
            if ($line -match $startPattern) { $inStarter = $true; continue }
            if ($inStarter) {
                $s = [regex]::Match($line, $starterPattern)
                if ($s.Success) { $starter.Add($s.Groups[1].Value + $s.Groups[2].Value) }
                elseif ($line.Trim() -eq '') { $starter.Add('') }
                else { throw "${Path}: LAB region $step has a starter line that does not start with '//>': $line" }
            } else {
                $solution.Add($line)
            }
        }

        if ($Mode -eq 'solution') {
            $out.AddRange($solution)
        } else {
            $out.Add("$indent// TODO Lab ${step}: $title")
            $out.Add("$indent//   Stuck? From the Labs folder run: .\Get-Hint.ps1 -Lab $LabNumber")
            $out.AddRange($starter)
        }
    }

    if (-not $changed) { return $null }
    return ($out -join $newline)
}

function Convert-Folder([string]$Root, [int]$LabNumber, [string]$Mode) {
    $count = 0
    Get-ChildItem $Root -Recurse -File -Filter *.cs | ForEach-Object {
        $result = Convert-LabRegions $_.FullName $LabNumber $Mode
        if ($null -ne $result) {
            [System.IO.File]::WriteAllText($_.FullName, $result, [System.Text.UTF8Encoding]::new($false))
            $count++
        }
    }
    # A leftover marker means a region of the wrong lab is still in this version: a mistake in src\.
    $left = Get-ChildItem $Root -Recurse -File -Filter *.cs | Select-String -Pattern '// LAB:|^\s*//>' -List
    if ($left) { throw "Markers left in ${Root}: $($left.Path -join ', ')" }
    return $count
}

foreach ($n in ($Lab | Sort-Object -Unique)) {
    $info = $labs[$n]
    $source = Join-Path $srcRoot $info.Version
    $labDir = Join-Path $labsRoot $info.Folder
    $startDir = Join-Path $labDir 'start'
    $solutionDir = Join-Path $labDir 'solution'
    if (-not (Test-Path $labDir)) { New-Item -ItemType Directory -Path $labDir | Out-Null }

    Write-Host "Lab ${n}: $($info.Folder) from src\$($info.Version)" -ForegroundColor Cyan
    Copy-AppFolder $source $startDir

    if ($n -eq 1) {
        $null = Convert-Folder $startDir 1 'start'
        Write-Host '  start     copy of v0 (no edits in Lab 1)'
        continue
    }

    Copy-AppFolder $source $solutionDir
    $solved = Convert-Folder $solutionDir $n 'solution'
    $started = Convert-Folder $startDir $n 'start'
    if ($started -eq 0) { throw "src\$($info.Version) has no LAB: regions for Lab $n." }
    Write-Host "  solution  $solved file(s) with Lab $n regions resolved"
    Write-Host "  start     $started file(s) with TODOs"

    # The last rung of the hint ladder: the full diff from start to solution.
    $hintsDir = Join-Path $labDir 'hints'
    if (-not (Test-Path $hintsDir)) { New-Item -ItemType Directory -Path $hintsDir | Out-Null }
    Push-Location $labDir
    try {
        $diff = git -c core.autocrlf=false -c core.safecrlf=false diff --no-index --no-color --ignore-cr-at-eol -- start solution 2>$null
    } finally { Pop-Location }
    $diffText = (($diff | Where-Object { $_ -notlike 'index *' }) -join "`n") -replace '(?m)^(diff --git |--- |\+\+\+ )a/', '$1' -replace '(?m)^(diff --git \S+ |\+\+\+ )b/', '$1'
    [System.IO.File]::WriteAllText((Join-Path $hintsDir 'solution.diff'), $diffText + "`n", [System.Text.UTF8Encoding]::new($false))
    Write-Host "  hints     solution.diff ($(@($diff | Where-Object { $_ -like 'diff --git*' }).Count) file(s))"
}

if ($Build) {
    $failed = @()
    foreach ($n in ($Lab | Sort-Object -Unique)) {
        foreach ($kind in 'start', 'solution') {
            $sln = Join-Path $labsRoot "$($labs[$n].Folder)/$kind/Northstar.Labs.slnx"
            if (-not (Test-Path $sln)) { continue }
            Write-Host "Building Lab $n $kind..." -NoNewline
            $output = dotnet build $sln --nologo -v quiet 2>&1
            if ($LASTEXITCODE -ne 0) {
                Write-Host ' FAILED' -ForegroundColor Red
                $output | Select-String ': error ' | ForEach-Object { Write-Host "  $($_.Line.Trim())" -ForegroundColor Red }
                $failed += "Lab $n $kind"
            } else {
                $warnings = @($output | Select-String ': warning ' | ForEach-Object { $_.Line.Trim() } | Sort-Object -Unique)
                Write-Host " ok$(if ($warnings) { " ($($warnings.Count) warning(s))" })" -ForegroundColor Green
            }
        }
    }
    if ($failed) { throw "Build failed: $($failed -join ', ')" }
}
