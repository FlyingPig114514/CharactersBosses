@echo off
rem ===========================================================================
rem  Hidden launcher for the scheduled task \CharacterBosses-FeishuPull.
rem
rem  Why: the task used to call powershell.exe directly, which created a VISIBLE
rem  console window in the interactive session and stole focus (user 2026-12-05:
rem  it popped up during a boss fight and froze the screen for ~5 seconds).
rem  Now feishu-group-pull-hidden.vbs starts this file with window style 0
rem  (SW_HIDE), so no window is ever created.
rem
rem  Output is appended to ..\.tmp\feishu-pull.log (gitignored) because a hidden
rem  run leaves no console to look at. ~400 bytes per run, so no rotation needed.
rem
rem  NOTE: keep this file ASCII-only. cmd.exe reads .cmd as ANSI, so UTF-8
rem  comments with CJK text get mangled and break parsing.
rem ===========================================================================
setlocal
rem Force UTF-8 output so the redirected log is readable (cmd defaults to the ANSI codepage).
chcp 65001 >nul 2>&1
if not exist "%~dp0..\.tmp" mkdir "%~dp0..\.tmp" >nul 2>&1
echo ===== start %DATE% %TIME% ===== >> "%~dp0..\.tmp\feishu-pull.log"
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0feishu-group-pull.ps1" >> "%~dp0..\.tmp\feishu-pull.log" 2>&1
exit /b %ERRORLEVEL%
