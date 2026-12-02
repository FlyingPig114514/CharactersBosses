# v0.2.1062: add the missing FOOL_TAROT_BOSS.* keys to every language's monsters.json
# (FOOL_TAROT_BOSS is the 0.113-only "Fool Tarot" variant monster; we created FOOL_BOSS.*
#  keys but forgot this variant => the monster title resolved to the raw loc key, which the
#  player saw inside the "Lock On" hover tooltip: monsters.FOOL_TAROT_BOSS.name)
# ASCII-only on purpose: Windows PowerShell 5.1 reads a BOM-less .ps1 as ANSI.
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent (Split-Path -Parent $MyInvocation.MyCommand.Path)
$enc = New-Object System.Text.UTF8Encoding($false)
$langs = @('deu','eng','esp','fra','ind','ita','jpn','kor','pol','ptb','rus','spa','tha','tur','zhs','zht')
$suffixes = @('name','title','moves.CHARBOSS_PLAY.title')

function Esc([string]$s) {
    $s = $s.Replace('\', '\\')
    $s = $s.Replace('"', '\"')
    $s = $s.Replace("`r", '')
    $s = $s.Replace("`n", '\n')
    $s = $s.Replace("`t", '\t')
    return $s
}

$total = 0
foreach ($lang in $langs) {
    $path = Join-Path $root ("content/localization/{0}/monsters.json" -f $lang)
    if (-not (Test-Path $path)) { Write-Host ("[skip] {0} (no file)" -f $lang); continue }

    $json = Get-Content $path -Raw -Encoding UTF8 | ConvertFrom-Json
    $base = @{}
    foreach ($p in $json.PSObject.Properties) {
        if ($p.Name -like 'FOOL_BOSS.*') { $base[$p.Name.Substring('FOOL_BOSS.'.Length)] = $p.Value }
    }

    $text = [System.IO.File]::ReadAllText($path, [System.Text.Encoding]::UTF8)
    $lines = @()
    foreach ($suffix in $suffixes) {
        if (-not $base.ContainsKey($suffix)) { continue }
        $key = 'FOOL_TAROT_BOSS.' + $suffix
        if ($text -match ('"' + [regex]::Escape($key) + '"\s*:')) { continue }
        $lines += ('  "' + $key + '":  "' + (Esc $base[$suffix]) + '",')
    }
    if ($lines.Count -eq 0) { Write-Host ("[ok] {0} keys=0" -f $lang); continue }

    $idx = $text.LastIndexOf('}')
    $head = $text.Substring(0, $idx).TrimEnd()
    if (-not $head.EndsWith(',')) { $head = $head + ',' }
    $block = ($lines -join "`r`n").TrimEnd(',')
    $out = $head + "`r`n" + $block + "`r`n}" + "`r`n"
    try { $null = $out | ConvertFrom-Json } catch { throw "$path : JSON invalid -> $($_.Exception.Message)" }
    [System.IO.File]::WriteAllText($path, $out, $enc)
    Write-Host ("[ok] {0} keys={1}" -f $lang, $lines.Count)
    $total += $lines.Count
}
Write-Host ("[done] added {0} keys" -f $total)
