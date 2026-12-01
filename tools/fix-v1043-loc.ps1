# repair: the previous run wrote "KEY VALUE": "" instead of "KEY": "VALUE".
# Recover the value from the mangled key text and rebuild the pair.
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent (Split-Path -Parent $MyInvocation.MyCommand.Path)
$enc = New-Object System.Text.UTF8Encoding($false)

function Repair([string]$path, [string]$key) {
    $text = [System.IO.File]::ReadAllText($path, [System.Text.Encoding]::UTF8)
    $pattern = '"' + [regex]::Escape($key) + ' ([^"]*)": ""'
    $m = [regex]::Match($text, $pattern)
    if (-not $m.Success) { return $false }
    $value = $m.Groups[1].Value
    $replacement = '"' + $key + '": "' + $value + '"'
    $text = $text.Replace($m.Value, $replacement)
    try { $null = $text | ConvertFrom-Json } catch { throw "$path : JSON invalid -> $($_.Exception.Message)" }
    [System.IO.File]::WriteAllText($path, $text, $enc)
    return $true
}

$fixed = 0
foreach ($lang in (Get-ChildItem (Join-Path $root 'content\localization') -Directory)) {
    $pPow = Join-Path $lang.FullName 'powers.json'
    $pRel = Join-Path $lang.FullName 'relics.json'
    if (Repair $pPow 'IRONCLAD_CHAMPION_BELT_POWER.title') { $fixed++ }
    if (Repair $pRel 'NEOW_BLESSING.hover.label') { $fixed++ }
}
Write-Host "[repair] fixed $fixed lines"
