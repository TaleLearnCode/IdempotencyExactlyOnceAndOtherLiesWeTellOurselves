<#
.SYNOPSIS
    Stops the running lab app: closes its three windows (mock carrier, web client, Function host).

.DESCRIPTION
    Finds the windows Start-Lab.ps1 opened (any lab, start or solution, or a src version) and stops each one with
    everything it started. The emulators keep running. Start-Lab.ps1 calls this itself, so you only need it when you
    want the ports free without starting anything else.

.PARAMETER Quiet
    Print nothing when no lab app is running.

.EXAMPLE
    .\Stop-Lab.ps1
#>
[CmdletBinding()]
param([switch]$Quiet)

$labsRoot = $PSScriptRoot

# The windows Start-Lab.ps1 opens are PowerShell processes whose command line sets a "Lab ..." window title and moves
# into an app folder under this Labs folder.
$windows = @(Get-CimInstance Win32_Process -Filter "Name='pwsh.exe' OR Name='powershell.exe'" -ErrorAction SilentlyContinue |
    Where-Object {
        $_.ProcessId -ne $PID -and $_.CommandLine -and
        $_.CommandLine.Contains($labsRoot) -and $_.CommandLine -match "WindowTitle = 'Lab "
    })

if ($windows.Count -eq 0) {
    if (-not $Quiet) { Write-Host 'No lab app is running.' }
    return
}

$titles = $windows | ForEach-Object { if ($_.CommandLine -match "WindowTitle = '([^']+)'") { $Matches[1] } } | Sort-Object -Unique
Write-Host "Stopping the running lab app: $($titles -join ', ')"
foreach ($window in $windows) {
    # /T stops the whole tree: dotnet run, the app it started, and func.exe with its worker.
    taskkill /PID $window.ProcessId /T /F 2>&1 | Out-Null
}

# Give Windows a moment to release the ports.
for ($i = 0; $i -lt 20; $i++) {
    $busy = Get-NetTCPConnection -State Listen -LocalPort 7401, 7402, 7403 -ErrorAction SilentlyContinue
    if (-not $busy) { break }
    Start-Sleep -Milliseconds 250
}
