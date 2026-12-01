# 为 v0.2.1038（削弱机器人：三条规则做成可见 buff「彩虹 / 好奇 / 燃料」）追加 16 语言本地化键。
# 只往每个 content/localization/<lang>/powers.json 的最后一个 } 之前插入 6 个键，不重排已有内容。
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent (Split-Path -Parent $MyInvocation.MyCommand.Path)

$data = @{
  eng = @{
    orbT = 'Rainbow';      orbD = 'Whenever you Channel 5 orbs, gain 1 Focus.'
    focT = 'Curious';      focD = 'Whenever you play a Power card, gain 1 Focus.'
    staT = 'Fuel';         staD = 'The first time you draw a Status card each turn, Exhaust it, gain 1 Energy, and draw 1 card.'
  }
  zhs = @{
    orbT = '彩虹';         orbD = '每当你生成 5 个充能球，获得 1 点集中。'
    focT = '好奇';         focD = '每当你打出一张能力牌，获得 1 点集中。'
    staT = '燃料';         staD = '每回合你第一次抽到状态牌时，将其消耗，获得 1 点能量并抽 1 张牌。'
  }
  zht = @{
    orbT = '彩虹';         orbD = '每當你生成 5 個充能球，獲得 1 點集中。'
    focT = '好奇';         focD = '每當你打出一張能力牌，獲得 1 點集中。'
    staT = '燃料';         staD = '每回合你第一次抽到狀態牌時，將其消耗，獲得 1 點能量並抽 1 張牌。'
  }
  deu = @{
    orbT = 'Regenbogen';   orbD = 'Jedes Mal, wenn du 5 Kugeln kanalisierst, erhältst du 1 Fokus.'
    focT = 'Neugierig';    focD = 'Jedes Mal, wenn du eine Kraftkarte spielst, erhältst du 1 Fokus.'
    staT = 'Treibstoff';   staD = 'Wenn du in einem Zug die erste Statuskarte ziehst, wird sie erschöpft; du erhältst 1 Energie und ziehst 1 Karte.'
  }
  esp = @{
    orbT = 'Arcoíris';     orbD = 'Cada vez que canalizas 5 orbes, obtienes 1 de Enfoque.'
    focT = 'Curiosidad';   focD = 'Cada vez que juegas una carta de Poder, obtienes 1 de Enfoque.'
    staT = 'Combustible';  staD = 'La primera vez que robas una carta de Estado cada turno, se Agota, obtienes 1 de Energía y robas 1 carta.'
  }
  spa = @{
    orbT = 'Arcoíris';     orbD = 'Cada vez que canalizas 5 orbes, obtienes 1 de Enfoque.'
    focT = 'Curiosidad';   focD = 'Cada vez que juegas una carta de Poder, obtienes 1 de Enfoque.'
    staT = 'Combustible';  staD = 'La primera vez que robas una carta de Estado cada turno, se Agota, obtienes 1 de Energía y robas 1 carta.'
  }
  fra = @{
    orbT = 'Arc-en-ciel';  orbD = 'Chaque fois que vous canalisez 5 orbes, vous gagnez 1 de Concentration.'
    focT = 'Curiosité';    focD = 'Chaque fois que vous jouez une carte Pouvoir, vous gagnez 1 de Concentration.'
    staT = 'Carburant';    staD = 'La première fois que vous piochez une carte Statut à chaque tour, elle est Épuisée ; vous gagnez 1 Énergie et piochez 1 carte.'
  }
  ind = @{
    orbT = 'Pelangi';          orbD = 'Setiap kali kamu menyalurkan 5 orb, kamu memperoleh 1 Fokus.'
    focT = 'Penasaran';        focD = 'Setiap kali kamu memainkan kartu Power, kamu memperoleh 1 Fokus.'
    staT = 'Bahan Bakar';      staD = 'Pertama kali kamu menarik kartu Status setiap giliran, kartu itu Dihabiskan; kamu memperoleh 1 Energi dan menarik 1 kartu.'
  }
  ita = @{
    orbT = 'Arcobaleno';       orbD = 'Ogni volta che canalizzi 5 sfere, ottieni 1 di Concentrazione.'
    focT = 'Curiosità';        focD = 'Ogni volta che giochi una carta Potere, ottieni 1 di Concentrazione.'
    staT = 'Carburante';       staD = 'La prima volta che peschi una carta Stato in ogni turno, viene Esaurita; ottieni 1 Energia e peschi 1 carta.'
  }
  jpn = @{
    orbT = '虹';               orbD = 'オーブを5個生成するたび、集中を1得る。'
    focT = '好奇心';           focD = 'パワーカードをプレイするたび、集中を1得る。'
    staT = '燃料';             staD = '各ターンで初めてステータスカードを引いた時、それを消滅させ、エネルギーを1得てカードを1枚引く。'
  }
  kor = @{
    orbT = '무지개';           orbD = '구체를 5개 생성할 때마다 집중을 1 얻습니다.'
    focT = '호기심';           focD = '파워 카드를 사용할 때마다 집중을 1 얻습니다.'
    staT = '연료';             staD = '매 턴 처음으로 상태 카드를 뽑을 때, 그 카드를 소멸시키고 에너지를 1 얻으며 카드를 1장 뽑습니다.'
  }
  pol = @{
    orbT = 'Tęcza';            orbD = 'Za każdym razem, gdy naładujesz 5 kul, zyskujesz 1 Skupienia.'
    focT = 'Ciekawość';        focD = 'Za każdym razem, gdy zagrasz kartę Mocy, zyskujesz 1 Skupienia.'
    staT = 'Paliwo';           staD = 'Za pierwszym razem w każdej turze, gdy dobierzesz kartę Statusu, zostaje ona Wyczerpana, a ty zyskujesz 1 Energii i dobierasz 1 kartę.'
  }
  ptb = @{
    orbT = 'Arco-íris';        orbD = 'Sempre que você canalizar 5 orbes, ganhe 1 de Foco.'
    focT = 'Curiosidade';      focD = 'Sempre que você jogar uma carta de Poder, ganhe 1 de Foco.'
    staT = 'Combustível';      staD = 'Na primeira vez que você comprar uma carta de Status a cada turno, ela é Exaurida; você ganha 1 de Energia e compra 1 carta.'
  }
  rus = @{
    orbT = 'Радуга';           orbD = 'Каждый раз, когда вы направляете 5 сфер, вы получаете 1 ед. сосредоточения.'
    focT = 'Любопытство';      focD = 'Каждый раз, когда вы разыгрываете карту силы, вы получаете 1 ед. сосредоточения.'
    staT = 'Топливо';          staD = 'Первый раз за ход, когда вы берёте карту статуса, она сгорает: вы получаете 1 ед. энергии и берёте 1 карту.'
  }
  tha = @{
    orbT = 'รุ้ง';             orbD = 'ทุกครั้งที่คุณสร้างลูกแก้ว 5 ลูก คุณจะได้รับสมาธิ 1 หน่วย'
    focT = 'ความอยากรู้';      focD = 'ทุกครั้งที่คุณเล่นการ์ดพลัง คุณจะได้รับสมาธิ 1 หน่วย'
    staT = 'เชื้อเพลิง';       staD = 'เทิร์นละครั้ง เมื่อคุณจั่วการ์ดสถานะเป็นครั้งแรก การ์ดนั้นจะถูกเผาไหม้ คุณจะได้รับพลังงาน 1 หน่วยและจั่วการ์ด 1 ใบ'
  }
  tur = @{
    orbT = 'Gökkuşağı';        orbD = 'Her 5 küre oluşturduğunda 1 Odak kazanırsın.'
    focT = 'Merak';            focD = 'Her bir Güç kartı oynadığında 1 Odak kazanırsın.'
    staT = 'Yakıt';            staD = 'Her tur ilk kez bir Durum kartı çektiğinde, o kart Tükenir; 1 Enerji kazanır ve 1 kart çekersin.'
  }
}

$enc = New-Object System.Text.UTF8Encoding($false)
$done = 0

foreach ($lang in $data.Keys) {
  $path = Join-Path $root ("content/localization/{0}/powers.json" -f $lang)
  if (-not (Test-Path $path)) { Write-Host "[skip] $lang (no powers.json)"; continue }

  $text = [System.IO.File]::ReadAllText($path, [System.Text.Encoding]::UTF8)
  if ($text -match 'DEFECT_BLESSING_ORB_POWER\.title') { Write-Host "[skip] $lang (already has keys)"; continue }

  $d = $data[$lang]
  $lines = @(
    ('  "DEFECT_BLESSING_ORB_POWER.title": "{0}",' -f $d.orbT)
    ('  "DEFECT_BLESSING_ORB_POWER.description": "{0}",' -f $d.orbD)
    ('  "DEFECT_BLESSING_FOCUS_POWER.title": "{0}",' -f $d.focT)
    ('  "DEFECT_BLESSING_FOCUS_POWER.description": "{0}",' -f $d.focD)
    ('  "DEFECT_BLESSING_STATUS_POWER.title": "{0}",' -f $d.staT)
    ('  "DEFECT_BLESSING_STATUS_POWER.description": "{0}"' -f $d.staD)
  )
  $block = ($lines -join "`r`n")

  $idx = $text.LastIndexOf('}')
  if ($idx -lt 0) { throw "$lang : no closing brace" }
  $head = $text.Substring(0, $idx).TrimEnd()
  if (-not $head.EndsWith(',')) { $head = $head + ',' }
  $out = $head + "`r`n" + $block + "`r`n}" + "`r`n"

  # 校验：改完后能被 JSON 解析
  try { $null = $out | ConvertFrom-Json } catch { throw "$lang : JSON invalid after insert -> $($_.Exception.Message)" }

  [System.IO.File]::WriteAllText($path, $out, $enc)
  Write-Host "[ok] $lang"
  $done++
}

Write-Host "[done] $done languages updated"
