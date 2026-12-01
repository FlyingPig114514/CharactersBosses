# v0.2.1043: rewrite DEFECT_BLESSING_ORB_POWER.description (rainbow now = one of each of 5 orb kinds)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent (Split-Path -Parent $MyInvocation.MyCommand.Path)
$enc = New-Object System.Text.UTF8Encoding($false)

$texts = @{
  zhs = '每当你凑齐 5 种不同的充能球各一个，获得 1 点集中。'
  zht = '每當你湊齊 5 種不同的充能球各一個，獲得 1 點集中。'
  eng = 'Whenever you gather one of each of 5 different orb types, gain 1 Focus.'
  deu = 'Jedes Mal, wenn du von 5 verschiedenen Kugelarten je eine gesammelt hast, erhältst du 1 Fokus.'
  esp = 'Cada vez que reúnas uno de cada uno de 5 tipos de orbe distintos, obtienes 1 de Enfoque.'
  spa = 'Cada vez que reúnas uno de cada uno de 5 tipos de orbe distintos, obtienes 1 de Enfoque.'
  fra = 'Chaque fois que vous réunissez un orbe de chacune des 5 espèces d''orbes, vous gagnez 1 de Concentration.'
  ind = 'Setiap kali kamu mengumpulkan satu dari masing-masing 5 jenis orb berbeda, kamu memperoleh 1 Fokus.'
  ita = 'Ogni volta che raccogli un''orbita di ciascuno dei 5 tipi diversi, ottieni 1 di Concentrazione.'
  jpn = '5種類のオーブを1個ずつ集めるたび、集中を1得る。'
  kor = '서로 다른 5종류의 구체를 하나씩 모을 때마다 집중을 1 얻습니다.'
  pol = 'Za każdym razem, gdy zbierzesz po jednej z 5 różnych rodzajów kul, zyskujesz 1 Skupienia.'
  ptb = 'Sempre que você reunir um de cada um dos 5 tipos de orbe diferentes, ganhe 1 de Foco.'
  rus = 'Каждый раз, когда вы соберёте по одной сфере каждого из 5 разных видов, вы получаете 1 ед. сосредоточения.'
  tha = 'ทุกครั้งที่คุณรวมลูกแก้วต่างชนิด 5 ชนิดได้ชนิดละ 1 ลูก คุณจะได้รับสมาธิ 1 หน่วย'
  tur = '5 farklı küre türünün her birinden birer tane topladığında 1 Odak kazanırsın.'
}

$key = 'DEFECT_BLESSING_ORB_POWER.description'
$done = 0
foreach ($lang in $texts.Keys) {
    $path = Join-Path $root ("content/localization/{0}/powers.json" -f $lang)
    $text = [System.IO.File]::ReadAllText($path, [System.Text.Encoding]::UTF8)
    $pattern = '"' + [regex]::Escape($key) + '":\s*"((?:[^"\\]|\\.)*)"'
    $m = [regex]::Match($text, $pattern)
    if (-not $m.Success) { Write-Host "[miss] $lang"; continue }
    $newLine = '"' + $key + '": "' + $texts[$lang] + '"'
    $text = $text.Substring(0, $m.Index) + $newLine + $text.Substring($m.Index + $m.Length)
    try { $null = $text | ConvertFrom-Json } catch { throw "$path : JSON invalid -> $($_.Exception.Message)" }
    [System.IO.File]::WriteAllText($path, $text, $enc)
    Write-Host "[ok] $lang"
    $done++
}
Write-Host "[done] $done languages"
