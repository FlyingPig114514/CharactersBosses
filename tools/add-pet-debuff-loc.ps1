# v0.2.1059: 「无瑕」（玩家召唤物免疫 debuff 的标记 buff）的文案 —— powers 表，3 个键 × 16 语言
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent (Split-Path -Parent $MyInvocation.MyCommand.Path)
$enc = New-Object System.Text.UTF8Encoding($false)

$data = @{
  zhs = @{ t = '无瑕'; d = '{Pet}不会受到负面效果影响。'; pd = '该召唤物' }
  zht = @{ t = '無瑕'; d = '{Pet}不會受到負面效果影響。'; pd = '該召喚物' }
  eng = @{ t = 'Flawless'; d = '{Pet} is unaffected by negative effects.'; pd = 'This summon' }
  deu = @{ t = 'Makellos'; d = '{Pet} wird von negativen Effekten nicht beeinflusst.'; pd = 'Diese Beschwörung' }
  esp = @{ t = 'Impecable'; d = '{Pet} no se ve afectado por efectos negativos.'; pd = 'Esta invocación' }
  spa = @{ t = 'Impecable'; d = '{Pet} no se ve afectado por efectos negativos.'; pd = 'Esta invocación' }
  fra = @{ t = 'Immaculé'; d = '{Pet} n''est pas affecté par les effets négatifs.'; pd = 'Cette invocation' }
  ind = @{ t = 'Tanpa Cela'; d = '{Pet} tidak terpengaruh oleh efek negatif.'; pd = 'Makhluk panggilan ini' }
  ita = @{ t = 'Immacolato'; d = '{Pet} non è influenzato dagli effetti negativi.'; pd = 'Questa evocazione' }
  jpn = @{ t = '無瑕'; d = '{Pet}は負の効果を受けない。'; pd = 'この召喚物' }
  kor = @{ t = '무결'; d = '{Pet}은(는) 부정적인 효과의 영향을 받지 않습니다.'; pd = '이 소환물' }
  pol = @{ t = 'Nieskazitelny'; d = '{Pet} nie jest podatny na negatywne efekty.'; pd = 'Ta przywołana istota' }
  ptb = @{ t = 'Imaculado'; d = '{Pet} não é afetado por efeitos negativos.'; pd = 'Esta invocação' }
  rus = @{ t = 'Безупречность'; d = '{Pet} не подвержен негативным эффектам.'; pd = 'Этот призыв' }
  tha = @{ t = 'ไร้ที่ติ'; d = '{Pet}ไม่ได้รับผลกระทบจากผลเชิงลบ'; pd = 'สิ่งอัญเชิญนี้' }
  tur = @{ t = 'Kusursuz'; d = '{Pet} olumsuz etkilerden etkilenmez.'; pd = 'Bu çağrı' }
}

function Add-Keys([string]$path, [hashtable]$d) {
    $text = [System.IO.File]::ReadAllText($path, [System.Text.Encoding]::UTF8)
    $pairs = [ordered]@{
        'PET_DEBUFF_IMMUNITY_POWER.title'        = $d.t
        'PET_DEBUFF_IMMUNITY_POWER.description'  = $d.d
        'PET_DEBUFF_IMMUNITY_POWER.pet_default'  = $d.pd
    }
    $lines = @()
    foreach ($k in $pairs.Keys) {
        $v = $pairs[$k]
        if ([string]::IsNullOrEmpty($v)) { continue }
        if ($text -match ('"' + [regex]::Escape($k) + '"\s*:')) { continue }
        $lines += ('  "' + $k + '": "' + $v + '",')
    }
    if ($lines.Count -eq 0) { return 0 }
    $idx = $text.LastIndexOf('}')
    $head = $text.Substring(0, $idx).TrimEnd()
    if (-not $head.EndsWith(',')) { $head = $head + ',' }
    $block = ($lines -join "`r`n").TrimEnd(',')
    $out = $head + "`r`n" + $block + "`r`n}" + "`r`n"
    try { $null = $out | ConvertFrom-Json } catch { throw "$path : JSON invalid -> $($_.Exception.Message)" }
    [System.IO.File]::WriteAllText($path, $out, $enc)
    return $lines.Count
}

$done = 0
foreach ($lang in $data.Keys) {
    $path = Join-Path $root ("content/localization/{0}/powers.json" -f $lang)
    $n = Add-Keys $path $data[$lang]
    Write-Host ("[ok] $lang keys=$n")
    $done++
}
Write-Host "[done] $done languages"
