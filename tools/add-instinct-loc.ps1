# v0.2.1064: 华丽猎重做 —— 特殊效果「本能反应」的文案
#   powers 表：SILENT_INSTINCT_POWER.title / .description
#   monsters 表：SILENT_BOSS.instinct / SILENT_BOSS.instinct_dread
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent (Split-Path -Parent $MyInvocation.MyCommand.Path)
$enc = New-Object System.Text.UTF8Encoding($false)

$data = @{
  zhs = @{
    t  = '本能反应'
    d  = '你每打出一张攻击牌，静默猎手就丢弃 1 张牌并抽 1 张牌。'
    m  = "本能反应`n你每打出一张[gold]攻击牌[/gold]，静默猎手就丢弃 1 张牌并抽 1 张牌。`n她有一套真正的[gold]抽牌堆[/gold]与[gold]弃牌堆[/gold]：战斗中点她手牌下方的按钮可以点开查看。"
    md = "本能反应`n你每打出一张[gold]攻击牌[/gold]，静默猎手就丢弃 1 张牌并抽 1 张牌。`n她有一套真正的[gold]抽牌堆[/gold]与[gold]弃牌堆[/gold]：战斗中点她手牌下方的按钮可以点开查看。`n恐惧模式：她的[gold]华丽收场[/gold]是升级版。"
  }
  zht = @{
    t  = '本能反應'
    d  = '你每打出一張攻擊牌，靜默獵手就丟棄 1 張牌並抽 1 張牌。'
    m  = "本能反應`n你每打出一張[gold]攻擊牌[/gold]，靜默獵手就丟棄 1 張牌並抽 1 張牌。`n她有一套真正的[gold]抽牌堆[/gold]與[gold]棄牌堆[/gold]：戰鬥中點她手牌下方的按鈕可以點開查看。"
    md = "本能反應`n你每打出一張[gold]攻擊牌[/gold]，靜默獵手就丟棄 1 張牌並抽 1 張牌。`n她有一套真正的[gold]抽牌堆[/gold]與[gold]棄牌堆[/gold]：戰鬥中點她手牌下方的按鈕可以點開查看。`n恐懼模式：她的[gold]華麗收場[/gold]是升級版。"
  }
  eng = @{
    t  = 'Instinct'
    d  = 'Whenever you play an Attack, the Silent discards 1 card and draws 1 card.'
    m  = "Instinct`nWhenever you play an [gold]Attack[/gold], the Silent discards 1 card and draws 1 card.`nShe has a real [gold]draw pile[/gold] and [gold]discard pile[/gold]: click the buttons under her hand during combat to look at them."
    md = "Instinct`nWhenever you play an [gold]Attack[/gold], the Silent discards 1 card and draws 1 card.`nShe has a real [gold]draw pile[/gold] and [gold]discard pile[/gold]: click the buttons under her hand during combat to look at them.`nDread: her [gold]Grand Finale[/gold] is upgraded."
  }
  deu = @{
    t  = 'Instinkt'
    d  = 'Immer wenn du einen Angriff spielst, wirft die Stille 1 Karte ab und zieht 1 Karte.'
    m  = "Instinkt`nImmer wenn du einen [gold]Angriff[/gold] spielst, wirft die Stille 1 Karte ab und zieht 1 Karte.`nSie hat einen echten [gold]Ziehstapel[/gold] und [gold]Ablagestapel[/gold]: Klicke im Kampf auf die Schaltflaechen unter ihrer Hand."
    md = "Instinkt`nImmer wenn du einen [gold]Angriff[/gold] spielst, wirft die Stille 1 Karte ab und zieht 1 Karte.`nSie hat einen echten [gold]Ziehstapel[/gold] und [gold]Ablagestapel[/gold]: Klicke im Kampf auf die Schaltflaechen unter ihrer Hand.`nFurcht: ihr [gold]Grosses Finale[/gold] ist verbessert."
  }
  esp = @{
    t  = 'Instinto'
    d  = 'Cada vez que juegas un Ataque, la Silenciosa descarta 1 carta y roba 1 carta.'
    m  = "Instinto`nCada vez que juegas un [gold]Ataque[/gold], la Silenciosa descarta 1 carta y roba 1 carta.`nTiene un [gold]mazo de robo[/gold] y un [gold]mazo de descartes[/gold] reales: pulsa los botones bajo su mano durante el combate."
    md = "Instinto`nCada vez que juegas un [gold]Ataque[/gold], la Silenciosa descarta 1 carta y roba 1 carta.`nTiene un [gold]mazo de robo[/gold] y un [gold]mazo de descartes[/gold] reales: pulsa los botones bajo su mano durante el combate.`nTerror: su [gold]Gran Final[/gold] esta mejorada."
  }
  spa = @{
    t  = 'Instinto'
    d  = 'Cada vez que juegas un Ataque, la Silenciosa descarta 1 carta y roba 1 carta.'
    m  = "Instinto`nCada vez que juegas un [gold]Ataque[/gold], la Silenciosa descarta 1 carta y roba 1 carta.`nTiene un [gold]mazo de robo[/gold] y un [gold]mazo de descartes[/gold] reales: pulsa los botones bajo su mano durante el combate."
    md = "Instinto`nCada vez que juegas un [gold]Ataque[/gold], la Silenciosa descarta 1 carta y roba 1 carta.`nTiene un [gold]mazo de robo[/gold] y un [gold]mazo de descartes[/gold] reales: pulsa los botones bajo su mano durante el combate.`nTerror: su [gold]Gran Final[/gold] esta mejorada."
  }
  fra = @{
    t  = 'Instinct'
    d  = 'Chaque fois que vous jouez une Attaque, la Silencieuse defausse 1 carte et pioche 1 carte.'
    m  = "Instinct`nChaque fois que vous jouez une [gold]Attaque[/gold], la Silencieuse defausse 1 carte et pioche 1 carte.`nElle a une vraie [gold]pioche[/gold] et une vraie [gold]defausse[/gold] : cliquez sur les boutons sous sa main pendant le combat."
    md = "Instinct`nChaque fois que vous jouez une [gold]Attaque[/gold], la Silencieuse defausse 1 carte et pioche 1 carte.`nElle a une vraie [gold]pioche[/gold] et une vraie [gold]defausse[/gold] : cliquez sur les boutons sous sa main pendant le combat.`nEffroi : son [gold]Grand Final[/gold] est ameliore."
  }
  ind = @{
    t  = 'Naluri'
    d  = 'Setiap kali kamu memainkan Serangan, Silent membuang 1 kartu dan menarik 1 kartu.'
    m  = "Naluri`nSetiap kali kamu memainkan [gold]Serangan[/gold], Silent membuang 1 kartu dan menarik 1 kartu.`nDia punya [gold]tumpukan tarik[/gold] dan [gold]tumpukan buang[/gold] sungguhan: klik tombol di bawah tangannya saat bertarung."
    md = "Naluri`nSetiap kali kamu memainkan [gold]Serangan[/gold], Silent membuang 1 kartu dan menarik 1 kartu.`nDia punya [gold]tumpukan tarik[/gold] dan [gold]tumpukan buang[/gold] sungguhan: klik tombol di bawah tangannya saat bertarung.`nTeror: [gold]Grand Finale[/gold]-nya sudah diupgrade."
  }
  ita = @{
    t  = 'Istinto'
    d  = 'Ogni volta che giochi un Attacco, la Silenziosa scarta 1 carta e pesca 1 carta.'
    m  = "Istinto`nOgni volta che giochi un [gold]Attacco[/gold], la Silenziosa scarta 1 carta e pesca 1 carta.`nHa un vero [gold]mazzo di pesca[/gold] e [gold]mazzo degli scarti[/gold]: premi i pulsanti sotto la sua mano durante il combattimento."
    md = "Istinto`nOgni volta che giochi un [gold]Attacco[/gold], la Silenziosa scarta 1 carta e pesca 1 carta.`nHa un vero [gold]mazzo di pesca[/gold] e [gold]mazzo degli scarti[/gold]: premi i pulsanti sotto la sua mano durante il combattimento.`nTerrore: il suo [gold]Gran Finale[/gold] e potenziato."
  }
  jpn = @{
    t  = '本能的反応'
    d  = 'あなたがアタックをプレイするたび、サイレントは1枚捨てて1枚ドローする。'
    m  = "本能的反応`nあなたが[gold]アタック[/gold]をプレイするたび、サイレントは1枚捨てて1枚ドローする。`n彼女は本物の[gold]山札[/gold]と[gold]捨て札[/gold]を持っている：戦闘中に彼女の手札の下のボタンを押すと見られる。"
    md = "本能的反応`nあなたが[gold]アタック[/gold]をプレイするたび、サイレントは1枚捨てて1枚ドローする。`n彼女は本物の[gold]山札[/gold]と[gold]捨て札[/gold]を持っている：戦闘中に彼女の手札の下のボタンを押すと見られる。`n戦慄：彼女の[gold]グランドフィナーレ[/gold]は強化されている。"
  }
  kor = @{
    t  = '본능 반응'
    d  = '당신이 공격 카드를 낼 때마다 사일런트가 카드 1장을 버리고 1장을 뽑습니다.'
    m  = "본능 반응`n당신이 [gold]공격[/gold] 카드를 낼 때마다 사일런트가 카드 1장을 버리고 1장을 뽑습니다.`n그녀는 진짜 [gold]뽑을 카드 더미[/gold]와 [gold]버린 카드 더미[/gold]를 가지고 있습니다: 전투 중 그녀의 손패 아래 버튼을 누르면 볼 수 있습니다."
    md = "본능 반응`n당신이 [gold]공격[/gold] 카드를 낼 때마다 사일런트가 카드 1장을 버리고 1장을 뽑습니다.`n그녀는 진짜 [gold]뽑을 카드 더미[/gold]와 [gold]버린 카드 더미[/gold]를 가지고 있습니다: 전투 중 그녀의 손패 아래 버튼을 누르면 볼 수 있습니다.`n공포: 그녀의 [gold]그랜드 피날레[/gold]는 강화되어 있습니다."
  }
  pol = @{
    t  = 'Instynkt'
    d  = 'Za kazdym razem, gdy zagrasz Atak, Milczaca odrzuca 1 karte i dobiera 1 karte.'
    m  = "Instynkt`nZa kazdym razem, gdy zagrasz [gold]Atak[/gold], Milczaca odrzuca 1 karte i dobiera 1 karte.`nMa prawdziwy [gold]stos doboru[/gold] i [gold]stos odrzuconych[/gold]: kliknij przyciski pod jej reka podczas walki."
    md = "Instynkt`nZa kazdym razem, gdy zagrasz [gold]Atak[/gold], Milczaca odrzuca 1 karte i dobiera 1 karte.`nMa prawdziwy [gold]stos doboru[/gold] i [gold]stos odrzuconych[/gold]: kliknij przyciski pod jej reka podczas walki.`nGrozа: jej [gold]Wielki Final[/gold] jest ulepszony."
  }
  ptb = @{
    t  = 'Instinto'
    d  = 'Sempre que voce joga um Ataque, a Silenciosa descarta 1 carta e compra 1 carta.'
    m  = "Instinto`nSempre que voce joga um [gold]Ataque[/gold], a Silenciosa descarta 1 carta e compra 1 carta.`nEla tem um [gold]monte de compra[/gold] e um [gold]monte de descarte[/gold] de verdade: clique nos botoes sob a mao dela durante o combate."
    md = "Instinto`nSempre que voce joga um [gold]Ataque[/gold], a Silenciosa descarta 1 carta e compra 1 carta.`nEla tem um [gold]monte de compra[/gold] e um [gold]monte de descarte[/gold] de verdade: clique nos botoes sob a mao dela durante o combate.`nPavor: o [gold]Grand Finale[/gold] dela e aprimorado."
  }
  rus = @{
    t  = 'Инстинкт'
    d  = 'Каждый раз, когда вы разыгрываете Атаку, Тишина сбрасывает 1 карту и берёт 1 карту.'
    m  = "Инстинкт`nКаждый раз, когда вы разыгрываете [gold]Атаку[/gold], Тишина сбрасывает 1 карту и берёт 1 карту.`nУ неё настоящая [gold]колода добора[/gold] и [gold]стопка сброса[/gold]: нажмите кнопки под её рукой во время боя."
    md = "Инстинкт`nКаждый раз, когда вы разыгрываете [gold]Атаку[/gold], Тишина сбрасывает 1 карту и берёт 1 карту.`nУ неё настоящая [gold]колода добора[/gold] и [gold]стопка сброса[/gold]: нажмите кнопки под её рукой во время боя.`nУжас: её [gold]Гранд-финал[/gold] улучшен."
  }
  tha = @{
    t  = 'สัญชาตญาณ'
    d  = 'ทุกครั้งที่คุณเล่นการ์ดโจมตี Silent จะทิ้ง 1 ใบและจั่ว 1 ใบ'
    m  = "สัญชาตญาณ`nทุกครั้งที่คุณเล่น[gold]การ์ดโจมตี[/gold] Silent จะทิ้ง 1 ใบและจั่ว 1 ใบ`nเธอมี[gold]กองจั่ว[/gold]และ[gold]กองทิ้ง[/gold]จริง กดปุ่มใต้มือของเธอระหว่างต่อสู้เพื่อดู"
    md = "สัญชาตญาณ`nทุกครั้งที่คุณเล่น[gold]การ์ดโจมตี[/gold] Silent จะทิ้ง 1 ใบและจั่ว 1 ใบ`nเธอมี[gold]กองจั่ว[/gold]และ[gold]กองทิ้ง[/gold]จริง กดปุ่มใต้มือของเธอระหว่างต่อสู้เพื่อดู`nความหวาดกลัว: [gold]Grand Finale[/gold] ของเธอถูกอัปเกรด"
  }
  tur = @{
    t  = 'Ic gudusu'
    d  = 'Her Saldiri oynadiginda Sessiz 1 kart atar ve 1 kart ceker.'
    m  = "Ic gudusu`nHer [gold]Saldiri[/gold] oynadiginda Sessiz 1 kart atar ve 1 kart ceker.`nGercek bir [gold]cekme destesi[/gold] ve [gold]atilan kartlar destesi[/gold] var: savas sirasinda elinin altindaki dugmelere bas."
    md = "Ic gudusu`nHer [gold]Saldiri[/gold] oynadiginda Sessiz 1 kart atar ve 1 kart ceker.`nGercek bir [gold]cekme destesi[/gold] ve [gold]atilan kartlar destesi[/gold] var: savas sirasinda elinin altindaki dugmelere bas.`nDehset: [gold]Grand Finale[/gold] gelismis."
  }
}

function Add-Keys([string]$path, [System.Collections.Specialized.OrderedDictionary]$pairs) {
    $text = [System.IO.File]::ReadAllText($path, [System.Text.Encoding]::UTF8)
    $lines = @()
    foreach ($k in $pairs.Keys) {
        $v = $pairs[$k]
        if ([string]::IsNullOrEmpty($v)) { continue }
        if ($text -match ('"' + [regex]::Escape($k) + '"\s*:')) { continue }
        # ⚠ 先把字面换行/回车转成 \n 转义：Godot 用严格 JSON 解析器，字符串里出现真实的 0x0A 会直接报
        #   Failed to parse language file（v0.2.1064 踩过这个坑）
        $safe = $v.Replace("`r`n", '\n').Replace("`n", '\n').Replace("`r", '\n')
        $safe = $safe -replace '"', '\"'
        $lines += ('    "' + $k + '":  "' + $safe + '",')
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
    $d = $data[$lang]

    $powers = [ordered]@{
        'SILENT_INSTINCT_POWER.title'       = $d.t
        'SILENT_INSTINCT_POWER.description' = $d.d
    }
    $n1 = Add-Keys (Join-Path $root ("content/localization/{0}/powers.json" -f $lang)) $powers

    $monsters = [ordered]@{
        'SILENT_BOSS.instinct'       = $d.m
        'SILENT_BOSS.instinct_dread' = $d.md
    }
    $n2 = Add-Keys (Join-Path $root ("content/localization/{0}/monsters.json" -f $lang)) $monsters

    Write-Host ("[ok] {0} powers+{1} monsters+{2}" -f $lang, $n1, $n2)
    $done++
}
Write-Host "[done] $done languages"
