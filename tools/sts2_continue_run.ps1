# Bring Slay the Spire 2 from the main menu into the saved run - WITHOUT clicking
# screen coordinates.
#
# Why (2026-12-22, user: "launching keeps going off, cannot test"): the old flow was
#   launch_sts2.ps1 -> wait_sts2.ps1 -> capture.ps1 -ClickX 1025 -ClickY 926
# and that absolute click only lands when the window happens to be maximized at 0,0
# with the menu card at the same place. Any other window geometry = the click misses.
#
# Now:
#   1. tools\sts2_window.ps1  -> maximize + move to 0,0 (one deterministic geometry)
#   2. POST /api/v1/menu {"action":"continue_run"} on the STS2MenuControl mod (port
#      8081) and RETRY it: it answers 409 "Cannot continue run" while the main menu
#      is not fully ready (screen still IN_GAME/loading), so the retry loop is what
#      makes it reliable instead of a one-shot call.
#   3. wait for the STS2MCP state (port 15526) to leave "menu".
#
# NOTE: Windows PowerShell 5.1 reads .ps1 as ANSI -> keep this file ASCII-only.
param(
    [int]$TimeoutSeconds = 150,
    [int]$PollMs = 1500,
    [int]$MenuPort = 8081,
    [int]$McpPort = 15526,
    [switch]$SkipWindowFix
)

function Post-Json([string]$Url, [string]$Body) {
    try {
        $r = Invoke-WebRequest -Uri $Url -Method POST -Body $Body -ContentType "application/json" `
             -TimeoutSec 15 -UseBasicParsing -ErrorAction Stop
        return $r.Content
    } catch {
        # 409 / 400 come back as an exception; the body still tells us the screen.
        try { return $_.Exception.Response.Content } catch { return ("ERR " + $_.Exception.Message) }
    }
}

function Get-McpState {
    try {
        $c = (Invoke-WebRequest -Uri ("http://localhost:$McpPort/api/v1/singleplayer") -TimeoutSec 15 `
              -UseBasicParsing -ErrorAction Stop).Content
        if ($c -match '"state_type"\s*:\s*"([^"]+)"') { return $Matches[1] }
        return "unknown"
    } catch { return "" }
}

if (-not $SkipWindowFix) {
    $fix = Join-Path $PSScriptRoot "sts2_window.ps1"
    if (Test-Path $fix) {
        & powershell -ExecutionPolicy Bypass -File $fix | Out-Host
    }
}

$deadline = (Get-Date).AddSeconds($TimeoutSeconds)
$attempt = 0
$lastErr = ""
$dispatched = $false
while ((Get-Date) -lt $deadline) {
    $attempt++
    # Already in a run? nothing to do.
    $st0 = Get-McpState
    if ($st0 -and $st0 -ne "menu" -and $st0 -ne "unknown") {
        Write-Host ("[continue] already in run, state_type=" + $st0)
        exit 0
    }
    $raw = Post-Json ("http://localhost:$MenuPort/api/v1/menu") '{"action":"continue_run"}'
    if ($raw -match '"status"\s*:\s*"ok"') {
        Write-Host ("[continue] ok on attempt " + $attempt + ": " + ($raw -replace "\s+", " "))
        $dispatched = $true
        break
    }
    $lastErr = ($raw -replace "\s+", " ")
    if ($lastErr.Length -gt 200) { $lastErr = $lastErr.Substring(0, 200) }
    # ⚠ 2026-12-22: ONLY retry on the one failure that is safe to retry -
    #   the menu answering 409 "Cannot continue run" because it is not ready yet.
    #   Anything else (timeout, connection reset, ...) means the action was probably
    #   ALREADY dispatched: retrying it makes NMainMenu.OnContinueButtonPressedAsync run
    #   twice -> "System.InvalidOperationException: State is already set." in
    #   RunManager.SetUpSavedSingleplayer -> BLACK MAIN MENU (that is what happened with
    #   the first version of this script). So: stop retrying and just wait for the state.
    if ($lastErr -notmatch 'Cannot continue run') {
        Write-Host ("[continue] non-retryable answer (probably already dispatched): " + $lastErr)
        $dispatched = $true
        break
    }
    Start-Sleep -Milliseconds $PollMs
}

if (-not $dispatched) {
    Write-Host ("[continue] FAILED after " + $attempt + " attempts; last answer: " + $lastErr)
    Write-Host "[continue] is the game past the 'mods warning' popup and on the main menu?"
    exit 1
}

# Wait for the run to actually load (MCP state leaves "menu").
$deadline2 = (Get-Date).AddSeconds(60)
while ((Get-Date) -lt $deadline2) {
    Start-Sleep -Milliseconds $PollMs
    $st = Get-McpState
    if ($st -and $st -ne "menu" -and $st -ne "unknown") {
        Write-Host ("[continue] run loaded, state_type=" + $st)
        exit 0
    }
}
Write-Host "[continue] action dispatched but state stayed 'menu' (MCP busy or load failed)"
exit 3

