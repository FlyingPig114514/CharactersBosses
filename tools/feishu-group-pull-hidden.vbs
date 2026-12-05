' ===========================================================================
'  feishu-group-pull-hidden.vbs -- scheduled-task entry point, NO window shown.
'
'  User 2026-12-05: "every hour at :40 a black box pops up ... it stole focus for
'  ~5 seconds while I was in a boss fight". Cause: the scheduled task
'  \CharacterBosses-FeishuPull called powershell.exe directly with
'  LogonType=Interactive, so Windows created a visible console in the desktop.
'
'  Fix: WScript.Shell.Run(cmd, 0, False)
'        arg 2 = 0     -> SW_HIDE (window fully hidden, never takes focus)
'        arg 3 = False -> do not wait (the task ends at once, the pull keeps
'                         running detached)
'  The real work is done by feishu-group-pull-hidden.cmd in this same folder.
'
'  Manual test (no window should appear at all):
'    wscript.exe //B //Nologo "<repo>\tools\feishu-group-pull-hidden.vbs"
'  then read <repo>\.tmp\feishu-pull.log
'
'  NOTE: keep this file ASCII-only. wscript reads .vbs as ANSI, so non-ASCII
'  bytes in comments can corrupt parsing on some systems.
' ===========================================================================
Option Explicit

Dim fso, sh, toolsDir, cmd
Set fso = CreateObject("Scripting.FileSystemObject")
Set sh = CreateObject("WScript.Shell")

' This file lives in <repo>\tools\, so the repo root is one level up.
toolsDir = fso.GetParentFolderName(WScript.ScriptFullName)

cmd = "cmd.exe /c """ & toolsDir & "\feishu-group-pull-hidden.cmd"""

' 0 = hidden window, False = do not wait
sh.Run cmd, 0, False
