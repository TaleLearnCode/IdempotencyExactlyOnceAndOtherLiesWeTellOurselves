<#
.SYNOPSIS
    Shows the next hint for a lab: first where to look, then what to change, then the full solution as a diff.

.DESCRIPTION
    Each run shows the next rung of the ladder and remembers how far you got (in .hint-progress.json, next to this
    script). Use -Level to see a particular rung again, and -Reset to start the ladder over.

      1  Where to look
      2  What to change
      3  The solution, as a diff from start to solution (Labs 2 to 4)

    Catching up instead: copy the lab's solution folder over your start folder, or run .\Start-Lab.ps1 -Lab N -Solution.

.PARAMETER Lab
    The lab, 1 to 4.

.PARAMETER Level
    Show this rung (1 to 3) instead of the next one.

.PARAMETER Reset
    Forget how far you got for this lab.

.EXAMPLE
    .\Get-Hint.ps1 -Lab 2
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [ValidateRange(1, 4)]
    [int]$Lab,
    [ValidateRange(1, 3)]
    [int]$Level,
    [switch]$Reset
)

$ErrorActionPreference = 'Stop'
$folders = @{ 1 = 'Lab1-BreakIt'; 2 = 'Lab2-Identity'; 3 = 'Lab3-Outbox'; 4 = 'Lab4-Reconcile' }
$hintsDir = Join-Path $PSScriptRoot "$($folders[$Lab])/hints"
$progressFile = Join-Path $PSScriptRoot '.hint-progress.json'

$rungs = @(
    @{ Title = 'Hint 1: where to look';  File = '1-where.md' }
    @{ Title = 'Hint 2: what to change'; File = '2-what.md' }
    @{ Title = 'Hint 3: the solution';   File = 'solution.diff' }
) | Where-Object { Test-Path (Join-Path $hintsDir $_.File) }

$progress = @{}
try {
    if (Test-Path $progressFile) {
        (Get-Content $progressFile -Raw | ConvertFrom-Json).PSObject.Properties | ForEach-Object { $progress[$_.Name] = [int]$_.Value }
    }
} catch { $progress = @{} }

if ($Reset) {
    $progress.Remove("$Lab")
    $progress | ConvertTo-Json | Set-Content $progressFile
    Write-Host "Hints for Lab $Lab start again from hint 1."
    return
}

$seen = if ($progress.ContainsKey("$Lab")) { $progress["$Lab"] } else { 0 }
$show = if ($Level) { $Level } else { [Math]::Min($seen + 1, $rungs.Count) }
if ($show -gt $rungs.Count) { throw "Lab $Lab has $($rungs.Count) hint(s)." }
$rung = $rungs[$show - 1]

Write-Host ''
Write-Host "Lab ${Lab} - $($rung.Title) ($show of $($rungs.Count))" -ForegroundColor Cyan
Write-Host ''
$content = Get-Content (Join-Path $hintsDir $rung.File)
if ($rung.File -like '*.diff') {
    Write-Host 'Lines starting with - are in your start folder; lines starting with + are the solution.' -ForegroundColor DarkGray
    Write-Host ''
    foreach ($line in $content) {
        $color = switch -Regex ($line) {
            '^(diff --git|index |--- |\+\+\+ )' { 'White'; break }
            '^@@'  { 'Cyan'; break }
            '^\+'  { 'Green'; break }
            '^-'   { 'Red'; break }
            default { 'Gray' }
        }
        Write-Host $line -ForegroundColor $color
    }
} else {
    $content | ForEach-Object { Write-Host $_ }
}
Write-Host ''

if ($show -gt $seen) {
    $progress["$Lab"] = $show
    try { $progress | ConvertTo-Json | Set-Content $progressFile } catch { }
}
if ($show -lt $rungs.Count) {
    Write-Host "Still stuck? Run .\Get-Hint.ps1 -Lab $Lab again for the next hint." -ForegroundColor DarkGray
} elseif ($Lab -ge 2) {
    Write-Host "Or catch up: close the lab windows and run .\Start-Lab.ps1 -Lab $Lab -Solution" -ForegroundColor DarkGray
}
