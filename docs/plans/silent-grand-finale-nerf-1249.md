# 华丽猎削弱 + 特殊效果改版（v0.2.1249 / 2026-12-14）

> 用户原话（本次唯一依据，逐字抄在下面，改设计先改这里）：
>
> 1. 「怎么**抽牌堆剩 7 张也开始凑了**，我希望**只有剩 0~6 张的时候能打出华丽**，不然有点太强了」
> 2. 「**削弱华丽猎**：把**绷带换成斗篷扣**，**进阶 8 改为获得绷带而不是升级那几张卡牌**」
> 3. 「修改她的**特殊效果**：本能反应：战斗开始时，**你获得 1 层无尽刀刃**。你每打出一张攻击牌，静默猎手就丢弃 1 张牌并抽 1 张牌。以此法抽或丢弃卡牌被视为在她回合内抽或丢弃卡牌。**每当静默猎手打出华丽收场时，将三张小刀加入所有玩家的弃牌堆**。她有一套真正的抽牌堆与弃牌堆：战斗中点她手牌下方的按钮可以点开查看。」
> 4. 「**恐惧模式增强**：修改特殊效果：本能反应：战斗开始时，**你获得 2 层无尽刀刃**。（其余同上）」
> 5. 「**PS：无尽刀刃只给被她锁定的玩家**。**恐惧模式不再升级华丽收场**」
> 6. 「『以此法抽或丢弃卡牌被视为在她回合内抽或丢弃卡牌。』**用来警告玩家**她在玩家回合内的抽牌和弃牌也会触发速行者、奇巧、绷带等。**目前该效果已经实现，就不用改了**」（只改文案）

## 1. 凑华丽窗口 8 → 6

* 落点：`src/Hooks/Core/GrandFinaleSilentBrain.cs` 的 `const int FinaleWindowMax` —— **8 → 6**。
* 这个常量是**唯一**的「允许凑华丽」闸门：② 抽牌堆为空（`drawLeft == 0`）与 ③′
  （`drawLeft > 0 && drawLeft <= FinaleWindowMax`）；`TryPlanGrandFinaleDraws` / `TryFindExactChain`
  只在这段里被调用。
* 意图只画 `Plan` 里的牌 ⇒ 抽牌堆 ≥7 张时她「不计划、不显示、不打」。收尾还有
  `DropIllegalGrandFinale` / 执行期 `PruneUnplayableGrandFinale` 两道复核。
* **没动**：`DrawCardProtectPileMax`（16）—— 那一条只是「抽牌牌别当燃料烧掉」的保护区间，
  与「能不能凑华丽」无关；它留着，0~6 那几格才有零件可用。
* 验证：`.tmp\sly-v1249-window.py`（200 条随机节奏 × 14 回合 × 2 个种子）

  | 窗口 | 种子 | P=7 的回合 | 其中计划含华丽 | P=8 的回合 | 其中计划含华丽 | P0~6 成功率 |
  |---|---|---|---|---|---|---|
  | 8（旧） | 777 | 160 | **112** | 216 | 0 | 99.9% |
  | 6（新） | 777 | 163 | **0** | 204 | 0 | 99.9% |
  | 8（旧） | 20261214 | 172 | **119** | 171 | 0 | 99.9% |
  | 6（新） | 20261214 | 175 | **0** | 179 | 0 | 99.9% |

  ⇒ 「堆 7 也开始凑」被复现（旧窗口 70% 的 P=7 回合计划里真有华丽收场）；新窗口恒 0；
  0~6 一格不掉（静态逐格表本来就是按 P=0~6 设计的，仍 7/7）。

## 2. 遗物：绷带 → 斗篷扣；进阶 8 发绷带

* 反编译（`.recon\src-decompiled\_types\MegaCrit\Sts2\Core\Models\Relics\`）：
  * **绷带 `ToughBandages`**（`TOUGH_BANDAGES`，Rare，`BlockVar(3)`）：`AfterCardDiscarded`
    = 「**你每在你的回合**丢弃一张牌，获得 3 点格挡」。
  * **斗篷扣 `CloakClasp`**（`CLOAK_CLASP`，Rare，`BlockVar(1, Unpowered)`）：
    `BeforeSideTurnEnd` = 「**在你的回合结束时，每有 1 张手牌，获得 1 点格挡**」。
* `GrandFinaleSilentScript.Relics()` 第 5 件：`ToughBandages` → `CloakClasp`。
* 斗篷扣对影子玩家**本来就有**手动结算：`Core/CloakClaspPlays.RunAtTurnEnd`
  （由 `CharBossMonster.PlayPlannedCards` 在**丢手牌之前**调，按 `CLOAK_CLASP` 认遗物）
  ⇒ 换过去即生效、不会双份。
* **绷带那条手动补跑保留**（`BossPiles.GrantBandagesBlock`）：原版绷带的
  `Owner.Creature.Side == CurrentSide` 条件把「玩家回合里的弃牌（= 本能反应）」全挡掉了，
  不补的话 A8 发的绷带就是一件空遗物。它按「身上真有 `ToughBandages`」判断
  ⇒ **A8 以下自动落空（0 格挡，正是这次要削的强度）／A8 起自动复活**。
* `BossDefs → SILENT_GRAND_FINALE`：
  * `AscensionUpgrades` 删掉 `(8, Neutralize) / (8, Untouchable) / (8, Deflect)`；
    **进阶 9 不动**（`Murder / Ricochet / DaggerThrow`）。
  * 新增 `AscensionRelics = { (8, ToughBandages) }`（走 `ShadowPlayerFactory` 的变体通道）。
  * 删掉 `DreadUpgrades = { GrandFinale }` ⇒ **恐惧模式不再升级华丽收场**。

## 3. 特殊效果新增两条

* **无尽刀刃** = 能力牌 `InfiniteBlades`（`INFINITE_BLADES`，1 费）⇒ 真正给的是 Power
  `MegaCrit.Sts2.Core.Models.Powers.InfiniteBladesPower`：
  `BeforeHandDraw` 里 `player == Owner.Player ⇒ Shiv.CreateInHand(Owner.Player, Amount, combat)`，
  即「**每层每回合给该玩家 1 张小刀**」（`PowerStackType.Counter` ⇒ 图标显示层数）。
* **战斗开始**：`BossHookBridge.FireCombatStart` → `InstinctReactionPower.GrantInfiniteBladesAtCombatStart`
  ⇒ `PowerCmd.Apply<InfiniteBladesPower>(ctx, player.Creature, layers, boss.Creature, null)`；
  只给 `BossLockOn.SpecialEffectAppliesTo(boss, player)` 那一位（单人=唯一玩家、多人=被锁定的那位）；
  `layers = DreadMode.IsActive ? 2 : 1`。
* **华丽收场 ⇒ 三张小刀进所有玩家弃牌堆**：`CharBossMonster.PlayOne`（那一手结算完之后）
  → `GrandFinaleSilentScript.GiveShivsAfterGrandFinaleAsync`：遍历 `BossLockOn.RealPlayers`，
  `combat.CreateCard(canonical Shiv, player)` + `CardPileCmd.AddGeneratedCardToCombat(card, pile, null, position)`；
  写死 3 张、恐惧模式不额外加；纯同步状态、不碰本机随机。
  * ★ **v0.2.1250 追加**（用户：「即恐惧模式下这三张小刀改为塞在抽牌堆」）：
    `dread = DreadMode.IsActive` ⇒ 普通模式 `PileType.Discard` + `CardPilePosition.Bottom`（原样）；
    **恐惧模式 `PileType.Draw` + `CardPilePosition.Top`**（反编译 `CardPileCmd.Add`：`Top => 0`）
    ⇒ 牌堆**顶**，玩家下一次抽牌就拿得到。数量仍是 3，日志按模式分两种。

## 4. 文案（16 语言）

`content/localization/<lang>/monsters.json` 的 `SILENT_BOSS.instinct` 与 `SILENT_BOSS.instinct_dread`，
16 个语言各 2 条全改；恐惧版删掉「她的华丽收场是升级版」那句、数字 1 → 2。
`tools\check-loc-keys.ps1` 逐语言跑：16/16 通过（「本地化 key 与代码类名一致 ✓」）。

zhs 两条新文案（★ **v0.2.1250 已把最后那句「洗牌 +1 力量」删掉**、恐惧版的小刀改抽牌堆）：

* `SILENT_BOSS.instinct`：
  `本能反应\n战斗开始时，你获得 [blue]1[/blue] 层无尽刀刃。\n你每打出一张[gold]攻击牌[/gold]，静默猎手就丢弃 1 张牌并抽 1 张牌。以此法抽或丢弃卡牌被视为在她回合内抽或丢弃卡牌。\n每当静默猎手打出[gold]华丽收场[/gold]时，将三张小刀加入所有玩家的[gold]弃牌堆[/gold]。\n她有一套真正的[gold]抽牌堆[/gold]与[gold]弃牌堆[/gold]：战斗中点她手牌下方的按钮可以点开查看。`
* `SILENT_BOSS.instinct_dread`：同上，`[blue]1[/blue]` → `[blue]2[/blue]`，
  且把 `[gold]弃牌堆[/gold]` → `[gold]抽牌堆[/gold]`（恐惧模式小刀进抽牌堆）。

⚠ 历史偏离（**已在 v0.2.1250 收掉**）：v0.2.1249 时用户给的新文案里没有「每当她洗牌时，她获得 1 点力量」
（那是 2026-12-04 用户自己另外要的、代码里 `InstinctReactionPower.OnSheShuffled` 在生效），
所以当时把那一句**追加在用户文案的最后一行**。用户 2026-12-14 明确「另外把那个洗牌获得力量删了」
⇒ **那一句文本 + 整条代码效果一起删除**，16 语言各删各语言的对应句。

## 5. 版本

`src/CharacterBosses.json` 0.2.1248 → **0.2.1249**；`BuildInfo.Tag` 最前面插入 v0.2.1249 那段，
原 v0.2.1248 段保留成「／另含 …」。

## 6. v0.2.1250（2026-12-14，同一批口径的两处追加）

> 用户原话（本次唯一依据）：
> 1. 「**恐惧模式改一下**：……每当静默猎手打出华丽收场时，将三张小刀加入所有玩家的**抽牌堆**……
>    即**恐惧模式下这三张小刀改为塞在抽牌堆**」
> 2. 「另外把**那个洗牌获得力量删了**」

* **恐惧模式小刀 → 抽牌堆顶**：`GiveShivsAfterGrandFinaleAsync` 里 `bool dread = DreadMode.IsActive;`
  ⇒ `pile = dread ? PileType.Draw : PileType.Discard`、
  `position = dread ? CardPilePosition.Top : CardPilePosition.Bottom`（普通模式等价于老代码的默认值）。
  `CardPileCmd.Add` 的 `Top => 0` ⇒ **牌堆顶**；三张都插下标 0，牌一模一样、顺序无所谓。
  数量仍 3、遍历 `BossLockOn.RealPlayers`、只读同步状态、try/catch 兜底。
  日志：普通 `…给所有玩家弃牌堆各 3 张小刀`／恐惧 `…给所有玩家抽牌堆各 3 张小刀`。
* **「洗牌 +1 力量」整条删除**：`InstinctReactionPower.OnSheShuffled` 方法 + `_shuffleLogs` + 日志整段删；
  调用点两处删掉（`BossPiles.Reshuffle`、`CharBossMonster.DoScriptedShuffleAsync`）。
  `BossPiles.Reshuffle` 的签名/参数**故意不动**。全仓 grep 已无 `OnSheShuffled` 代码引用。
* **文案 16 语言**：`SILENT_BOSS.instinct` / `SILENT_BOSS.instinct_dread` 删掉最后那句「洗牌 +1 力量」；
  恐惧版的小刀句 `弃牌堆` → `抽牌堆`（普通版不动）。`tools/check-loc-keys.ps1` 16/16 通过。

## v0.2.1251 / 2026-12-14：恐惧模式那三张小刀从「抽牌堆顶」改成「抽牌堆的随机位置」

> 用户更正（逐字，本次唯一依据）：「**不是抽牌堆顶，是抽牌堆的随机位置**」

* **落点**：`src/Hooks/Core/GrandFinaleSilentScript.cs` 的 `GiveShivsAfterGrandFinaleAsync`。
  `position = dread ? CardPilePosition.Random : CardPilePosition.Bottom`（普通模式一个字节不变）。
* **原版就有 `Random`**（`Entity/Cards/CardPilePosition.cs` 的枚举 = `None/Bottom/Top/Random`）：
  `CardPileCmd.Add` 里 `CardPilePosition.Random => card.Owner.RunState.Rng.Shuffle.NextInt(pile.Cards.Count + 1)`
  ⇒ 下标范围正好 `0 ~ 当前张数`；循环里**逐张**调用 ⇒ 第 2、3 张按**插入后的新张数**取模（各自独立随机）。
  不需要 `CardPile.AddInternal(index)` / `MoveTo*` 之类的二次搬运。
* **联机确定性**：不用 `Rng.Chaotic` / `System.Random` / 墙钟；`RunState.Rng.Shuffle` 是 `RunRngSet`
  里的**共享带计数器**随机流（整局一条、随存档 `ToSerializable` 序列化），每张牌恰好消耗 1 次 `NextInt`，
  消费顺序完全由同步量决定（玩家列表顺序、每人 3 张、只按 `IsInProgress` / 存活 / 影子玩家跳过）。
  原版 `BiiigHug`（大～抱抱）/ `FuneraryMask`（送葬面具）/ `Noisebot` 早就是这么塞牌的；
  本模组 `BossSnakeFormPower`（v0.2.923）同款先例。
  ⚠ 与 v0.2.1250（`Top`，零随机消耗）相比，这条路会把 `Shuffle` 流的消耗往前推 3×玩家数 次；
  由于消费序列完全确定，两端仍然一致 —— 但万一将来这条路上出现「一端跳过、一端没跳」的分叉，
  次选方案是「完全由同步状态推导下标、零随机消耗」（参照 v0.2.1174 那两处的做法）。
* **日志**（按人记账，用户口径）：
  `[CharBoss] 华丽猎：她打出【华丽收场】⇒ 给所有玩家抽牌堆各 3 张小刀（随机位置：P#12 → 12/7/3，抽牌堆 23）`；
  多人时用 `；` 连接每人一项；普通模式仍是老口径 `（N 名真人，共 M 张）`。
  下标是**插入当时**的下标（后面再插会把先前那张挤走）；`×` 表示原版 `success == false`（被「不加入牌堆」类钩子拦下）。
