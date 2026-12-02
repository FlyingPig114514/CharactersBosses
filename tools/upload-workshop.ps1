# upload-workshop.ps1 -- upload workshop\ to Steam, with the native-DLL problem already solved.
#
# WHY THIS WRAPPER EXISTS (2026-10-31):
#   Running the uploader as `dotnet bin\Release\net8.0\ModUploader.dll upload ...` fails with
#     System.DllNotFoundException: Unable to load DLL 'steam_api64' ... (0x8007007E)
#   because the process image is tools\dotnet\dotnet.exe, so Windows' "application directory"
#   for DLL search is tools\dotnet\ -- NOT the folder that contains steam_api64.dll.
#   Verified with a probe: NativeLibrary.Load("steam_api64") FAILS by name, works by full path.
#   Two working fixes (both verified):
#     a) run the apphost  bin\Release\net8.0\ModUploader.exe  (its own folder IS the app dir)
#        + DOTNET_ROOT so the apphost finds the .NET 8 runtime under tools\dotnet
#     b) prepend bin\Release\net8.0 to PATH and keep using `dotnet ....dll`
#   This script does (a).
#
# Usage:
#   powershell -ExecutionPolicy Bypass -File tools\upload-workshop.ps1
#   powershell -ExecutionPolicy Bypass -File tools\upload-workshop.ps1 -Args 'remove'
#   powershell -ExecutionPolicy Bypass -File tools\upload-workshop.ps1 -Help
#
# Steam must be running and logged in. On success the uploader writes mod_id.txt in the
# workspace (workshop\mod_id.txt) -- keep it, updates are matched by that id.
[CmdletBinding()]
param(
    # ⚠ 2026-11-10：这里**必须是绝对路径** —— 传 `..\..\workshop` 时 Steamworks 会报
    #   `k_EResultFileNotFound`（相对路径带着 `..`，Steam 那边解析不到），上传直接失败。
    #   空 = 由下面按脚本位置算成绝对路径；想换目录再显式传 -UploaderArgs。
    [string[]]$UploaderArgs = @(),
    [switch]$Help
)

$ErrorActionPreference = 'Stop'

$Root     = Split-Path -Parent $PSScriptRoot
$Proj     = Join-Path $Root 'sts2-mod-uploader-main\sts2-mod-uploader-main'
$Exe      = Join-Path $Proj 'bin\Release\net8.0\ModUploader.exe'
$Dll      = Join-Path $Proj 'bin\Release\net8.0\ModUploader.dll'
$DotnetRoot = Join-Path $Root 'tools\dotnet'

if (-not (Test-Path $Exe) -or -not (Test-Path $Dll)) {
    Write-Host 'Uploader is not built yet -- building it now...' -ForegroundColor Yellow
    $dotnet = Join-Path $Root 'tools\dotnet\dotnet.exe'
    if (-not (Test-Path $dotnet)) { Write-Host ("missing " + $dotnet) -ForegroundColor Red; exit 1 }
    Push-Location $Proj
    try {
        $out = & $dotnet build 'ModUploader.csproj' -c Release -v q 2>&1
        $errs = $out | Where-Object { $_ -match ': error ' }
        if ($errs) { $errs | ForEach-Object { Write-Host $_ -ForegroundColor Red }; exit 1 }
    }
    finally { Pop-Location }
}

$native = Join-Path $Proj 'bin\Release\net8.0\steam_api64.dll'
if (-not (Test-Path $native)) {
    $from = Join-Path $Proj 'steam\steam_api64.dll'
    if (Test-Path $from) {
        Copy-Item $from $native -Force
        Write-Host ('copied steam_api64.dll next to the uploader (' + $native + ')')
    }
    else { Write-Host 'WARNING: steam_api64.dll not found in bin or steam\ -- upload will fail' -ForegroundColor Yellow }
}
$appId = Join-Path $Proj 'bin\Release\net8.0\steam_appid.txt'
if (-not (Test-Path $appId) -and (Test-Path (Join-Path $Proj 'steam\steam_appid.txt'))) {
    Copy-Item (Join-Path $Proj 'steam\steam_appid.txt') $appId -Force
}

# apphost needs to know where the private .NET runtime lives
$env:DOTNET_ROOT = $DotnetRoot

# ── 上传前断言（v0.2.1063 新增）────────────────────────────────────────────
# 事故（2026-12-02）：有一次上传把**仓库根目录**当成了 workspace，而上传器只上传
#   `<workspace>\content`（见 UploadCommand.cs 的 SteamUGC.SetItemContent），
# 而仓库根的 `content\` 里只有 localization（112 个 json）
#   ⇒ 工坊包变成「只有 localization 目录 + 一个 charbosses_ui.txt」，
#     玩家反馈「除了 localization 别的文件夹都不见了」「游戏读不到 mod，重下也没用」。
# 从现在起真正上传之前先把包验一遍：不满足就直接失败，绝不再产出这种坏包。
function Assert-UploadContent([string]$ws) {
    $content = Join-Path $ws 'content'
    if (-not (Test-Path $content)) { throw "workspace 里没有 content 目录: $content" }

    # 坏包形态：content 下只有 localization（= 拿仓库根当 workspace 的后果）
    $top = @(Get-ChildItem $content -Directory | Select-Object -ExpandProperty Name)
    if ($top.Count -eq 1 -and $top[0] -eq 'localization') {
        throw 'content 下只有 localization ⇒ 这是坏包形态（多半把仓库根当 workspace 了），拒绝上传'
    }

    $modDir = Join-Path $content 'CharacterBosses'
    if (-not (Test-Path $modDir)) {
        throw "content 里没有 CharacterBosses 子目录: $modDir（正确做法：workspace = 仓库的 workshop\）"
    }

    # 每个文件都要在、而且不能是「0 字节 / 被截断」的
    $need = [ordered]@{
        'CharacterBosses.pck'             = 10MB
        'CharacterBosses.dll'             = 1KB
        'CharacterBosses.json'            = 100
        'CharacterBosses.Impl111.dll.bin' = 100KB
        'CharacterBosses.Impl113.dll.bin' = 100KB
    }
    Write-Host ('[assert] 上传包：' + $modDir) -ForegroundColor Cyan
    foreach ($k in $need.Keys) {
        $p = Join-Path $modDir $k
        if (-not (Test-Path $p)) { throw "上传包缺文件: $p" }
        $len = (Get-Item $p).Length
        if ($len -lt $need[$k]) {
            throw ("上传包文件过小: {0} = {1:N0} B（应 ≥ {2:N0} B）" -f $k, $len, $need[$k])
        }
        Write-Host ('         {0,-32} {1,12:N0} B' -f $k, $len)
    }
    Write-Host '[assert] 上传包 OK' -ForegroundColor Green
}

if ($UploaderArgs.Count -eq 0) {
    $wsAbs = (Resolve-Path (Join-Path $Root 'workshop')).Path
    Assert-UploadContent $wsAbs
    $UploaderArgs = @('upload', '-w', $wsAbs)
}

Push-Location $Proj
try {
    if ($Help) { & $Exe 'upload' '--help'; exit $LASTEXITCODE }
    Write-Host ('running: ModUploader.exe ' + ($UploaderArgs -join ' '))
    Write-Host ('workspace: ' + (Join-Path $Proj ($UploaderArgs[2])))
    & $Exe @UploaderArgs
    $code = $LASTEXITCODE
    Write-Host ''
    if ($code -eq 0) {
        Write-Host 'UPLOAD OK' -ForegroundColor Green
        $idFile = Join-Path $Root 'workshop\mod_id.txt'
        if (Test-Path $idFile) { Write-Host ('workshop item id: ' + ([System.IO.File]::ReadAllText($idFile).Trim())) }
    }
    else { Write-Host ('uploader exited with code ' + $code) -ForegroundColor Yellow }
    exit $code
}
finally { Pop-Location }
