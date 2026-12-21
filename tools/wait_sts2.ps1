# Wait for Slay the Spire 2 to start
param([int]$TimeoutSeconds = 60)

$startTime = Get-Date
while (((Get-Date) - $startTime).TotalSeconds -lt $TimeoutSeconds) {
    $tmpFile = Join-Path $env:TEMP "sts2_check.txt"
    tasklist /FI "IMAGENAME eq SlayTheSpire2.exe" /NH > $tmpFile 2>$null
    $content = Get-Content $tmpFile -Raw -ErrorAction SilentlyContinue
    Remove-Item $tmpFile -Force -ErrorAction SilentlyContinue
    if ($content -and $content -match "SlayTheSpire2\.exe\s+(\d+)") {
        Write-Host "Game started (PID: $($Matches[1]))"
        # 2026-12-22: do NOT stop here. The process exists long before its window and
        # the main menu do, so a click fired now just lands somewhere random
        # ("launching keeps going off"). Hand off to sts2_window.ps1 which waits for
        # the main window and forces ONE deterministic geometry (maximized at 0,0).
        $fix = Join-Path $PSScriptRoot "sts2_window.ps1"
        if (Test-Path $fix) {
            & powershell -ExecutionPolicy Bypass -File $fix -TimeoutSeconds 90
        }
        exit 0
    }
    Start-Sleep -Seconds 2
}
Write-Host "Game did not start within ${TimeoutSeconds}s"
exit 1
