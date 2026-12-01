# v0.2.1043: add three loc keys to all 16 languages.
#   powers.json : IRONCLAD_CHAMPION_BELT_POWER.title / .description   (Ironclad layer-3 visible buff)
#   relics.json : NEOW_BLESSING.hover.label ("第 {0} 层：" style) and NEOW_BLESSING.hover.sep
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent (Split-Path -Parent $MyInvocation.MyCommand.Path)

$data = @{
  zhs = @{ beltT = '冠军腰带'; beltD = '每当你给予[gold]易伤[/gold]时，给予 1 层[gold]虚弱[/gold]。'; label = '第 {0} 层：'; sep = '、' }
  zht = @{ beltT = '冠軍腰帶'; beltD = '每當你給予[gold]易傷[/gold]時，給予 1 層[gold]虛弱[/gold]。'; label = '第 {0} 層：'; sep = '、' }
  eng = @{ beltT = 'Champion Belt'; beltD = 'Whenever you apply [gold]Vulnerable[/gold], apply 1 [gold]Weak[/gold].'; label = 'Layer {0}: '; sep = ', ' }
  deu = @{ beltT = 'Championgürtel'; beltD = 'Jedes Mal, wenn du [gold]Verwundbar[/gold] anwendest, wende 1 [gold]Schwäche[/gold] an.'; label = 'Stufe {0}: '; sep = ', ' }
  esp = @{ beltT = 'Cinturón de campeón'; beltD = 'Cada vez que apliques [gold]Vulnerable[/gold], aplica 1 de [gold]Debilidad[/gold].'; label = 'Capa {0}: '; sep = ', ' }
  spa = @{ beltT = 'Cinturón de campeón'; beltD = 'Cada vez que apliques [gold]Vulnerable[/gold], aplica 1 de [gold]Debilidad[/gold].'; label = 'Capa {0}: '; sep = ', ' }
  fra = @{ beltT = 'Ceinture de champion'; beltD = 'Chaque fois que vous appliquez [gold]Vulnérable[/gold], appliquez 1 [gold]Faiblesse[/gold].'; label = 'Niveau {0} : '; sep = ', ' }
  ind = @{ beltT = 'Sabuk Juara'; beltD = 'Setiap kali kamu memberikan [gold]Rentan[/gold], berikan 1 [gold]Lemah[/gold].'; label = 'Lapisan {0}: '; sep = ', ' }
  ita = @{ beltT = 'Cintura del campione'; beltD = 'Ogni volta che applichi [gold]Vulnerabile[/gold], applica 1 di [gold]Debolezza[/gold].'; label = 'Livello {0}: '; sep = ', ' }
  jpn = @{ beltT = '王者のベルト'; beltD = '[gold]脆弱[/gold]を付与するたび、[gold]弱体[/gold]を1付与する。'; label = '第{0}層：'; sep = '、' }
  kor = @{ beltT = '챔피언 벨트'; beltD = '[gold]취약[/gold]을 부여할 때마다 [gold]약화[/gold]를 1 부여합니다.'; label = '{0}층: '; sep = ', ' }
  pol = @{ beltT = 'Pas mistrza'; beltD = 'Za każdym razem, gdy nałożysz [gold]Podatność[/gold], nałóż 1 [gold]Osłabienie[/gold].'; label = 'Poziom {0}: '; sep = ', ' }
  ptb = @{ beltT = 'Cinto de campeão'; beltD = 'Sempre que aplicar [gold]Vulnerável[/gold], aplique 1 de [gold]Fraqueza[/gold].'; label = 'Camada {0}: '; sep = ', ' }
  rus = @{ beltT = 'Пояс чемпиона'; beltD = 'Каждый раз, когда вы накладываете [gold]уязвимость[/gold], накладывайте 1 [gold]слабость[/gold].'; label = 'Слой {0}: '; sep = ', ' }
  tha = @{ beltT = 'เข็มขัดแชมป์'; beltD = 'ทุกครั้งที่คุณมอบ[gold]เปราะบาง[/gold] ให้มอบ[gold]อ่อนแอ[/gold] 1 ชั้น'; label = 'ชั้นที่ {0}: '; sep = ', ' }
  tur = @{ beltT = 'Şampiyon Kemeri'; beltD = '[gold]Kırılgan[/gold] uyguladığında 1 [gold]Zayıflık[/gold] uygula.'; label = 'Katman {0}: '; sep = ', ' }
}

$enc = New-Object System.Text.UTF8Encoding($false)
$done = 0

function Add-Keys([string]$path, [string[][]]$pairs) {
    $text = [System.IO.File]::ReadAllText($path, [System.Text.Encoding]::UTF8)
    $lines = @()
    foreach ($p in $pairs) {
        if ($text -match ('"' + [regex]::Escape($p[0]) + '"\s*:')) { continue }
        $lines += ('  "' + $p[0] + '": "' + $p[1] + '",')
    }
    if ($lines.Count -eq 0) { return 0 }
    # 最后一条去掉逗号：先全部带上逗号，再把插入块的最后一行逗号去掉
    $block = ($lines -join "`r`n")
    $idx = $text.LastIndexOf('}')
    $head = $text.Substring(0, $idx).TrimEnd()
    if (-not $head.EndsWith(',')) { $head = $head + ',' }
    # 收尾：把 block 末尾多余的逗号去掉
    $block = $block.TrimEnd(',')
    $out = $head + "`r`n" + $block + "`r`n}" + "`r`n"
    try { $null = $out | ConvertFrom-Json } catch { throw "$path : JSON invalid -> $($_.Exception.Message)" }
    [System.IO.File]::WriteAllText($path, $out, $enc)
    return $lines.Count
}

foreach ($lang in $data.Keys) {
    $d = $data[$lang]
    $pPow = Join-Path $root ("content/localization/{0}/powers.json" -f $lang)
    $pRel = Join-Path $root ("content/localization/{0}/relics.json" -f $lang)
    $n = 0
    $n += Add-Keys $pPow @(, @('IRONCLAD_CHAMPION_BELT_POWER.title', $d.beltT), @('IRONCLAD_CHAMPION_BELT_POWER.description', $d.beltD))
    $n += Add-Keys $pRel @(, @('NEOW_BLESSING.hover.label', $d.label), @('NEOW_BLESSING.hover.sep', $d.sep))
    Write-Host ("[ok] $lang  keys=$n")
    $done++
}
Write-Host "[done] $done languages"
