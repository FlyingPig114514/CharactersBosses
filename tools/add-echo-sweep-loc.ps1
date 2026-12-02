# v0.2.1053: 「回响斩击一网打尽」死亡提示的文案（relics 表，7 个键 × 16 语言）
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent (Split-Path -Parent $MyInvocation.MyCommand.Path)
$enc = New-Object System.Text.UTF8Encoding($false)

$data = @{
  zhs = @{
    pet   = '{character} 和{Pronoun}的{Pets}被[gold]静默猎手[/gold]用[gold]回响斩击[/gold]一网打尽了。'
    squad = '{character} 被[gold]静默猎手[/gold]用[gold]回响斩击[/gold]一网打尽了。'
    team  = '{character} 和{Pronoun}的队友{Teammates} 被[gold]静默猎手[/gold]用[gold]回响斩击[/gold]一网打尽了。'
    sep   = '、'; and = '与'; pd = '他'; pp = '它们'
  }
  zht = @{
    pet   = '{character} 和{Pronoun}的{Pets}被[gold]靜默獵手[/gold]用[gold]回響斬擊[/gold]一網打盡了。'
    squad = '{character} 被[gold]靜默獵手[/gold]用[gold]回響斬擊[/gold]一網打盡了。'
    team  = '{character} 和{Pronoun}的隊友{Teammates} 被[gold]靜默獵手[/gold]用[gold]回響斬擊[/gold]一網打盡了。'
    sep   = '、'; and = '與'; pd = '他'; pp = '它們'
  }
  eng = @{
    pet   = '{character} and {Pronoun} {Pets} were wiped out by the [gold]Silent[/gold]''s [gold]Echoing Slash[/gold].'
    squad = '{character} was wiped out by the [gold]Silent[/gold]''s [gold]Echoing Slash[/gold].'
    team  = '{character} and {Pronoun} teammates {Teammates} were wiped out by the [gold]Silent[/gold]''s [gold]Echoing Slash[/gold].'
    sep   = ', '; and = ' and '; pd = 'his'; pp = 'their'
  }
  deu = @{
    pet   = '{character} und {Pronoun} {Pets} wurden vom [gold]Stillen[/gold] mit [gold]Echo-Hieb[/gold] ausgelöscht.'
    squad = '{character} wurde vom [gold]Stillen[/gold] mit [gold]Echo-Hieb[/gold] ausgelöscht.'
    team  = '{character} und {Pronoun} Verbündeten {Teammates} wurden vom [gold]Stillen[/gold] mit [gold]Echo-Hieb[/gold] ausgelöscht.'
    sep   = ', '; and = ' und '; pd = 'sein'; pp = 'ihr'
  }
  esp = @{
    pet   = '{character} y {Pronoun} {Pets} fueron aniquilados por la [gold]Silenciosa[/gold] con [gold]Tajo Resonante[/gold].'
    squad = '{character} fue aniquilado por la [gold]Silenciosa[/gold] con [gold]Tajo Resonante[/gold].'
    team  = '{character} y {Pronoun} aliados {Teammates} fueron aniquilados por la [gold]Silenciosa[/gold] con [gold]Tajo Resonante[/gold].'
    sep   = ', '; and = ' y '; pd = 'su'; pp = 'su'
  }
  spa = @{
    pet   = '{character} y {Pronoun} {Pets} fueron aniquilados por la [gold]Silenciosa[/gold] con [gold]Tajo Resonante[/gold].'
    squad = '{character} fue aniquilado por la [gold]Silenciosa[/gold] con [gold]Tajo Resonante[/gold].'
    team  = '{character} y {Pronoun} aliados {Teammates} fueron aniquilados por la [gold]Silenciosa[/gold] con [gold]Tajo Resonante[/gold].'
    sep   = ', '; and = ' y '; pd = 'su'; pp = 'su'
  }
  fra = @{
    pet   = '{character} et {Pets}, {Pronoun} compagnons, ont été anéantis par la [gold]Silencieuse[/gold] avec [gold]Tranchant Résonnant[/gold].'
    squad = '{character} a été anéanti par la [gold]Silencieuse[/gold] avec [gold]Tranchant Résonnant[/gold].'
    team  = '{character} et {Pronoun} alliés {Teammates} ont été anéantis par la [gold]Silencieuse[/gold] avec [gold]Tranchant Résonnant[/gold].'
    sep   = ', '; and = ' et '; pd = 'son'; pp = 'leur'
  }
  ind = @{
    pet   = '{character} dan {Pets} milik{Pronoun} dilenyapkan oleh [gold]Silent[/gold] dengan [gold]Echoing Slash[/gold].'
    squad = '{character} dilenyapkan oleh [gold]Silent[/gold] dengan [gold]Echoing Slash[/gold].'
    team  = '{character} dan rekan {Pronoun} {Teammates} dilenyapkan oleh [gold]Silent[/gold] dengan [gold]Echoing Slash[/gold].'
    sep   = ', '; and = ' dan '; pd = 'nya'; pp = 'mereka'
  }
  ita = @{
    pet   = '{character} e {Pets} {Pronoun} sono stati annientati dalla [gold]Silenziosa[/gold] con [gold]Taglio Echeggiante[/gold].'
    squad = '{character} è stato annientato dalla [gold]Silenziosa[/gold] con [gold]Taglio Echeggiante[/gold].'
    team  = '{character} e {Pronoun} alleati {Teammates} sono stati annientati dalla [gold]Silenziosa[/gold] con [gold]Taglio Echeggiante[/gold].'
    sep   = ', '; and = ' e '; pd = 'suo'; pp = 'loro'
  }
  jpn = @{
    pet   = '{character} と{Pronoun}{Pets}は[gold]サイレント[/gold]の[gold]エコースラッシュ[/gold]で一掃された。'
    squad = '{character} は[gold]サイレント[/gold]の[gold]エコースラッシュ[/gold]で一掃された。'
    team  = '{character} と{Pronoun}仲間の{Teammates}は[gold]サイレント[/gold]の[gold]エコースラッシュ[/gold]で一掃された。'
    sep   = '、'; and = 'と'; pd = 'の'; pp = '彼らの'
  }
  kor = @{
    pet   = '{character}와 {Pronoun} {Pets}이(가) [gold]사일런트[/gold]의 [gold]에코 슬래시[/gold]에 전멸했습니다.'
    squad = '{character}이(가) [gold]사일런트[/gold]의 [gold]에코 슬래시[/gold]에 전멸했습니다.'
    team  = '{character}와 {Pronoun} 동료 {Teammates}이(가) [gold]사일런트[/gold]의 [gold]에코 슬래시[/gold]에 전멸했습니다.'
    sep   = ', '; and = ' 와 '; pd = '의'; pp = '그들의'
  }
  pol = @{
    pet   = '{character} oraz {Pets} {Pronoun} zostali zmieceni przez [gold]Milczącą[/gold] i jej [gold]Echo Cięcia[/gold].'
    squad = '{character} został zmieciony przez [gold]Milczącą[/gold] i jej [gold]Echo Cięcia[/gold].'
    team  = '{character} oraz {Pronoun} sojusznicy {Teammates} zostali zmieceni przez [gold]Milczącą[/gold] i jej [gold]Echo Cięcia[/gold].'
    sep   = ', '; and = ' i '; pd = 'jego'; pp = 'ich'
  }
  ptb = @{
    pet   = '{character} e {Pets} {Pronoun} foram dizimados pela [gold]Silenciosa[/gold] com [gold]Corte Ecoante[/gold].'
    squad = '{character} foi dizimado pela [gold]Silenciosa[/gold] com [gold]Corte Ecoante[/gold].'
    team  = '{character} e {Pronoun} aliados {Teammates} foram dizimados pela [gold]Silenciosa[/gold] com [gold]Corte Ecoante[/gold].'
    sep   = ', '; and = ' e '; pd = 'seu'; pp = 'seu'
  }
  rus = @{
    pet   = '{character} и {Pets} ({Pronoun}) были сметены [gold]Молчаливой[/gold] её [gold]Эхо-ударом[/gold].'
    squad = '{character} был сметён [gold]Молчаливой[/gold] её [gold]Эхо-ударом[/gold].'
    team  = '{character} и {Pronoun} союзники {Teammates} были сметены [gold]Молчаливой[/gold] её [gold]Эхо-ударом[/gold].'
    sep   = ', '; and = ' и '; pd = 'его'; pp = 'их'
  }
  tha = @{
    pet   = '{character} และ{Pets}ของ{Pronoun}ถูก[gold]ไซเลนต์[/gold]กวาดล้างด้วย[gold]เอคโค่สแลช[/gold]'
    squad = '{character} ถูก[gold]ไซเลนต์[/gold]กวาดล้างด้วย[gold]เอคโค่สแลช[/gold]'
    team  = '{character} และเพื่อน{Pronoun} {Teammates} ถูก[gold]ไซเลนต์[/gold]กวาดล้างด้วย[gold]เอคโค่สแลช[/gold]'
    sep   = ' '; and = 'และ'; pd = ''; pp = 'ของพวกเขา'
  }
  tur = @{
    pet   = '{character} ve {Pronoun} {Pets} [gold]Sessiz[/gold]''in [gold]Yankı Kesiği[/gold] ile yok edildi.'
    squad = '{character}, [gold]Sessiz[/gold]''in [gold]Yankı Kesiği[/gold] ile yok edildi.'
    team  = '{character} ve {Pronoun} takım arkadaşları {Teammates}, [gold]Sessiz[/gold]''in [gold]Yankı Kesiği[/gold] ile yok edildi.'
    sep   = ', '; and = ' ve '; pd = 'onun'; pp = 'onların'
  }
}

function Add-Keys([string]$path, [hashtable]$d) {
    $text = [System.IO.File]::ReadAllText($path, [System.Text.Encoding]::UTF8)
    $pairs = [ordered]@{
        'ECHO_SWEEP.pet'             = $d.pet
        'ECHO_SWEEP.squad'           = $d.squad
        'ECHO_SWEEP.team'            = $d.team
        'ECHO_SWEEP.sep'             = $d.sep
        'ECHO_SWEEP.and'             = $d.and
        'ECHO_SWEEP.pronoun_default' = $d.pd
        'ECHO_SWEEP.pronoun_plural'  = $d.pp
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
    $path = Join-Path $root ("content/localization/{0}/relics.json" -f $lang)
    $n = Add-Keys $path $data[$lang]
    Write-Host ("[ok] $lang keys=$n")
    $done++
}
Write-Host "[done] $done languages"
