# Normalize the Slay the Spire 2 window to ONE deterministic geometry.
#
# Why this exists (2026-12-22): the game restores whatever window position/size it
# had last time, so any automation that clicks a screen coordinate drifts as soon as
# the window is not maximized at (0,0) - "launching goes off, cannot test".
# This script waits for the main window, then maximizes it (or moves it to a given
# origin) so every later screenshot / click / capture script sees the same rect.
#
# NOTE: Windows PowerShell 5.1 reads .ps1 as ANSI -> keep this file ASCII-only.
param(
    [int]$TimeoutSeconds = 90,
    [int]$X = 0,
    [int]$Y = 0,
    [switch]$NoMaximize,
    [switch]$Quiet,
    [switch]$ForceResize
)

Add-Type @"
using System;
using System.Runtime.InteropServices;
public static class CbWinFix {
    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] public struct POINT { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] public struct WINDOWPLACEMENT {
        public int length; public int flags; public int showCmd;
        public POINT ptMinPosition; public POINT ptMaxPosition; public RECT rcNormalPosition;
    }
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr hWnd, out RECT r);
    [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);
    [DllImport("user32.dll")] public static extern bool MoveWindow(IntPtr hWnd, int X, int Y, int nWidth, int nHeight, bool repaint);
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr hWnd);
    [DllImport("user32.dll")] public static extern bool GetWindowPlacement(IntPtr hWnd, ref WINDOWPLACEMENT p);
    [DllImport("user32.dll")] public static extern int GetSystemMetrics(int nIndex);
    [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
    [DllImport("user32.dll")] public static extern IntPtr SetThreadDpiAwarenessContext(IntPtr ctx);
}
"@

try { [void][CbWinFix]::SetProcessDPIAware() } catch { }
try { [void][CbWinFix]::SetThreadDpiAwarenessContext([IntPtr](-4)) } catch { }   # PER_MONITOR_AWARE_V2

$deadline = (Get-Date).AddSeconds($TimeoutSeconds)
$proc = $null
while ((Get-Date) -lt $deadline) {
    $proc = Get-Process -Name "SlayTheSpire2" -ErrorAction SilentlyContinue | Select-Object -First 1
    if ($proc) {
        $proc.Refresh()
        if ($proc.MainWindowHandle -ne 0) { break }
    }
    Start-Sleep -Milliseconds 500
}
if (-not $proc) { Write-Host "ERROR: game not running"; exit 1 }
$hwnd = $proc.MainWindowHandle
if ($hwnd -eq 0) { Write-Host "ERROR: no main window handle after ${TimeoutSeconds}s"; exit 1 }

# Primary screen size in physical pixels (DPI aware above).
$sw = [CbWinFix]::GetSystemMetrics(0)   # SM_CXSCREEN
$sh = [CbWinFix]::GetSystemMetrics(1)   # SM_CYSCREEN

# ⚠ 2026-12-22: if the window is ALREADY maximized (showCmd == 3) do not touch it at
#   all - not even ShowWindow(SW_RESTORE)+SW_MAXIMIZE. Touching a Godot window while it
#   is still building the main menu is what left it on a black screen twice.
$placeBefore = New-Object CbWinFix+WINDOWPLACEMENT
$placeBefore.length = [System.Runtime.InteropServices.Marshal]::SizeOf($placeBefore)
$showCmdBefore = -1
try { if ([CbWinFix]::GetWindowPlacement($hwnd, [ref]$placeBefore)) { $showCmdBefore = $placeBefore.showCmd } } catch { }

if (-not $NoMaximize -and $showCmdBefore -ne 3) {
    [void][CbWinFix]::ShowWindow($hwnd, 9)    # SW_RESTORE (un-minimize)
    Start-Sleep -Milliseconds 200
    [void][CbWinFix]::ShowWindow($hwnd, 3)    # SW_MAXIMIZE
    Start-Sleep -Milliseconds 400
    if ($ForceResize) {
        [void][CbWinFix]::MoveWindow($hwnd, $X, $Y, $sw, $sh, $true)
        Start-Sleep -Milliseconds 400
    }
}

$r = New-Object CbWinFix+RECT
[void][CbWinFix]::GetWindowRect($hwnd, [ref]$r)
$w = $r.Right - $r.Left
$h = $r.Bottom - $r.Top

# ⚠ 2026-12-22: NEVER resize a running Godot window.
#   The first version of this script fell back to MoveWindow(0,0,2560,1600) when the
#   maximized rect (-11,-11 2582x1550, i.e. the invisible resize borders) did not match
#   the screen exactly. That resize happened while the main menu was still building and
#   left the game on a BLACK main menu ("stuck"). Only SW_MAXIMIZE is safe.
#   If the window ends up windowed, we just warn - the caller must not click blindly.
#   (Pass -ForceResize to opt in explicitly.)

# Report the placement (showCmd: 3 = maximized).
$place = New-Object CbWinFix+WINDOWPLACEMENT
$place.length = [System.Runtime.InteropServices.Marshal]::SizeOf($place)
$showCmd = -1
try { if ([CbWinFix]::GetWindowPlacement($hwnd, [ref]$place)) { $showCmd = $place.showCmd } } catch { }
$maximized = ($showCmd -eq 3) -or ($w -ge $sw - 8 -and $h -ge $sh - 8)

if (-not $Quiet) {
    Write-Host ("[window] pid=" + $proc.Id + " rect=" + $r.Left + "," + $r.Top + " " + $w + "x" + $h +
                " screen=" + $sw + "x" + $sh + " showCmd=" + $showCmd +
                " maximized=" + $maximized)
}

# Exit code: 0 = window is now in the deterministic full-screen geometry.
if ($maximized -or $NoMaximize) { exit 0 }
Write-Host "WARN: window is not full-screen ($w x $h on $sw x $sh) - coordinate clicking may drift"
exit 2
