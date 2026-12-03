# 华丽猎重做（v0.2.1064 起）

> 状态：**第一版已落地**（用户 2026-12-03 口径，后续大概率还要改）。
> 目标：把三层 3 号静默猎手 Boss「华丽猎」从**剧本 Boss**改成**真牌堆 Boss** ——
> 有真正的抽牌堆 / 手牌 / 弃牌堆（玩家可以点开看）、每回合真抽、真丢、真打。

---

## 1. 用户设计稿（逐字，改设计时对着看）

> 重做3层3号静默猎手boss华丽猎
> 特殊效果：本能反应（单体特殊效果）：你每打出一张攻击牌，静默猎手就丢弃1张牌并抽1张牌。
> 遗物：基本与之前相同，不过把水银沙漏换成锚
> 进阶8升级：中和、触不可及、偏折。进阶9升级：背刺、铭记死亡。恐惧暂定为升级华丽收场
> 为她建立真正的抽牌堆手牌和弃牌堆（能让玩家点开看）。卡组（括号中的数字是被丢弃优先级，
> 不是耗能，0最低，代表一定不会被丢弃，100则是最高）（这里的卡牌顺序也是每次洗牌后洗入抽牌堆的顺序，
> 速形者和背刺除外，它们都是第一回合打完就没了，后面洗牌不会有他们）：
> 速行者+（0）、背刺（0）、华丽收场（0，附魔王室认证）、打击（10）、防御（9）、翻越撑击（98）、
> 逃脱计划（6）、偏折（5）、触不可及（97）、扫腿（12）、投掷匕首（7）、谋杀（8）、隐秘匕首、残影（11）、
> 生存者（4）、铭记死亡（100）、中和（2）、杂技（1）、早有准备（1）、后空翻（1）、连续反弹（99）、
> 打击（10）、突然一拳（3）、防御（9）
> 最后几张牌时，她会尽量凑出能打华丽的方法（选择出或者不出杂技早有准备和后空翻）
> 第一回合必出速行者+和被刺
> 华丽收场如果没出就应该保留在手里

---

## 2. 卡组表（顺序 = 每次洗牌后洗进抽牌堆的顺序）

| # | 中文 | 卡片类型（`Id.Entry`） | 丢弃优先级 | 备注 |
|---|---|---|---|---|
| 1 | 速行者+ | `Speedster`（升级） | 0 | 能力牌，打出后离场 |
| 2 | 背刺 | `Backstab` | 0 | 消耗，打出后离场 |
| 3 | 华丽收场 | `GrandFinale` | 0 | **附魔王室认证**（`ROYALLY_APPROVED`） |
| 4 | 打击 | `StrikeSilent` | 10 | |
| 5 | 防御 | `DefendSilent` | 9 | |
| 6 | 翻越撑击 | `FlickFlack` | 98 | |
| 7 | 逃脱计划 | `EscapePlan` | 6 | |
| 8 | 偏折 | `Deflect` | 5 | |
| 9 | 触不可及 | `Untouchable` | 97 | |
| 10 | 扫腿 | `LegSweep` | 12 | |
| 11 | 投掷匕首 | `DaggerThrow` | 7 | |
| 12 | 谋杀 | `Murder` | 8 | |
| 13 | 隐秘匕首 | `HiddenDaggers` | **5（暂定）** | ⚠ 设计稿没给数字，先按 5，等用户定 |
| 14 | 残影 | `Blur` | 11 | |
| 15 | 生存者 | `Survivor` | 4 | |
| 16 | 铭记死亡 | `MementoMori` | 100 | 丢弃优先级最高 |
| 17 | 中和 | `Neutralize` | 2 | |
| 18 | 杂技 | `Acrobatics` | 1 | 凑华丽时可能**不打** |
| 19 | 早有准备 | `Prepared` | 1 | 同上 |
| 20 | 后空翻 | `Backflip` | 1 | 同上 |
| 21 | 连续反弹 | `Ricochet` | 99 | |
| 22 | 打击 | `StrikeSilent` | 10 | |
| 23 | 突然一拳 | `SuckerPunch` | 3 | |
| 24 | 防御 | `DefendSilent` | 9 | |

遗物（7 件，顺序照抄）：蛇之戒指 `RingOfTheSnake` / 涅奥的祝福 `NeowBlessing` / 弹珠袋 `BagOfMarbles` /
佩尔之肉 `PaelsFlesh` / 绷带 `ToughBandages` / 布质果实 `LoomingFruit` / **锚 `Anchor`**（换掉水银沙漏）。

---

## 3. 架构：为什么这次能给她真牌堆

架构里**本来就有**这条「没有剧本」的路（`CharBossMonster.Turn.cs`）：

```csharp
var script = Def.ScriptForAct(ActIndex);
var scriptedTurn = script?.TurnAt(TurnNumber);
...
if (scriptedTurn != null) BossScriptRunner.BuildHand(...);   // 剧本造手牌
else BossPiles.Draw(pcs, Math.Max(1, handSize));             // ★ 真抽牌
...
if (scriptedTurn != null) Plan.AddRange(BossScriptPlanner.Plan(...));
else Plan.AddRange(BossPlanner.Plan(this, pcs, Def));        // ★ 通用贪心 AI
```

所以只要把这一套的 `Script` 置空，她就有真的抽牌堆/手牌/弃牌堆了。需要补的只有四件事：

1. **洗牌顺序**：每回合开始（以及自己洗牌之后）把她的抽牌堆按上表顺序排好
   （`BossPiles.OrderDrawPile`；排序是**稳定**的 ⇒ 打乱的部分按原表顺序归位）。
2. **回合末保留华丽收场**：`BossPiles.DiscardHandKeepingRetain`（认 `CardKeyword.Retain`），
   进手牌那一刻给华丽收场的实例打上「保留」（`CardFinaleBrain.EnsureRetain`）。
3. **出牌 AI**：`Core/GrandFinaleSilentBrain.Plan`（见 §4），只在这一套设计上接管
   `BossPlanner.Plan` 的位置。
4. **玩家能点开看**：`UI/BossPileButtons`（见 §5）。

---

## 4. 出牌 AI（`Core\GrandFinaleSilentBrain.cs`）

每回合（玩家回合开始、`PrepareTurn` 里）算一次计划，规则按顺序：

1. **第 1 回合**：必打「速行者+」，再打「背刺」（用户点名）。
2. **抽牌堆为空 + 手里有华丽收场** ⇒ 先打华丽收场（决胜）。
3. **凑华丽**：手里有华丽收场、抽牌堆还剩 `R` 张、本回合还能花 `E` 点能量时，
   先按「抽牌效率」打 杂技(抽3) → 后空翻(抽2) → 逃脱计划/早有准备(抽1)，
   只要这样打下去能让抽牌堆见底、且之后**还有能量**打华丽收场，就打；否则这些牌**不打**（留着）。
4. **常规出牌**：剩下的能量按「价值序」贪心 ——
   防御类（生存者/偏折/触不可及/残影）→ 减益（中和/突然一拳/扫腿）→ 伤害（背刺/投掷匕首/连续反弹/翻越撑击/打击/谋杀）→ 其余。
   任何一张打出去都不能让「已经算好的凑华丽计划」落空。
5. 计划确定后：`BladesGrowth.RecomputeAll` + `PublishVanillaIntents` + `BossHandUi.Refresh`（沿用现有管线）。

> ⚠ 第一版刻意做成「确定性 + 可日志复盘」的贪心，不做搜索：用户要先看手感再改。

---

## 5. 特殊效果「本能反应」（`Powers\InstinctReactionPower.cs`）

- 挂在她身上（`SpecialPowerByAct` / 变体的 `SpecialPower`），Buff、`Counter` 显示触发次数。
- `AfterCardPlayed`：`cardPlay.Card.Owner.Creature.Monster == null`（真人玩家）
  + `CardType.Attack` + 是**她锁定的那位**（`BossLockOn.TargetFor`，单人局兜底唯一真人）
  ⇒ ① 按丢弃优先级丢她手里最高优先级那张（优先级 0 的不丢）；
    ② `BossPiles.Draw(pcs, 1)`；
    ③ 重算当回合计划 + 重发意图 + 刷新手牌 UI（`CharBossMonster.ReplanFromRealHand`，带次数上限）。
- 文案：`powers` 表 `SILENT_INSTINCT_POWER.title/.description`、
  `monsters` 表 `SILENT_BOSS.instinct` / `SILENT_BOSS.instinct_dread`（16 语言）。

---

## 6. 牌堆可见（`UI\BossPileButtons.cs`）

- 只在华丽猎这一套设计、战斗内、`BossHudLayer.Resolve` 成功时创建。
- 两个自建 `Button`：「抽牌堆 N」/「弃牌堆 M」；点击调
  `NCardPileScreen.ShowScreen(pcs.DrawPile / pcs.DiscardPile, hotkeys)`
  （反编译实证：`NCardPileScreen.ShowScreen(CardPile pile, string[] closeHotkeys)` **收的是牌堆本身**
  ⇒ 直接给她影子玩家的牌堆就能看，不需要是真的玩家）。
- 每帧（或她的手牌变化时）刷新计数；战斗结束释放。

---

## 7. 直接改的地方（逐条对代码）

| 文件 | 改动 |
|---|---|
| `Core\GrandFinaleSilentScript.cs` | 重写：`Deck()`（24 张，按表顺序）/`Relics()`（锚）/`DiscardPriority(entry)`/`DrawOrder()`/`IsGrandFinale(boss)`；旧的 10 回合剧本整段删除 |
| `Core\GrandFinaleSilentBrain.cs` | 新增：§4 的出牌 AI |
| `Powers\InstinctReactionPower.cs` | 新增：§5 |
| `Core\BossPiles.cs` | 新增 `DiscardHandKeepingRetain` / `DiscardByPriority` / `OrderDrawPile` |
| `Monsters\CharBossMonster.Turn.cs` | ① 第 155 行丢弃手牌 → 华丽猎走「保留版」；② 抽牌前排牌堆；③ 规划分支加 `GrandFinaleSilentBrain`；④ 新增 `ReplanFromRealHand` |
| `Monsters\CharBossMonster.cs` | 回合末丢弃手牌（~1533 行）同样走「保留版」 |
| `Core\BossDefs.cs` | 变体：`Script = null`、`SpecialLoc/Power`、`BlocksVanillaDraw = false`、`DreadUpgrades = [GrandFinale]`、进阶 8/9、`Deck/Relics` 用新表 |
| `UI\BossPileButtons.cs` | 新增：§6 |
| `content\localization\<16>\{powers,monsters}.json` | 新增 4 个 key |
| `src\CharacterBosses.json` + `Core\BuildInfo.cs` | 版本 → 0.2.1064 |

---

## 8. 待用户确认 / 已知取舍（第一版）

1. **隐秘匕首的丢弃优先级**设计稿没写，第一版按 **5**（和偏折同档）落地，等口径。
2. 「本能反应」第一版按**单体**理解 = 只数**被她锁定的那位**玩家的攻击牌（多人局其余的玩家打攻击牌不触发）。
3. 丢弃/抽取走的是静默牌堆操作（`BossPiles`，不出动画）；原版「弃牌触发」类遗物（绷带等）第一版**不**补跑。
4. 谋杀（`Murder`）的加伤第一版按「她本场已抽到的牌数」在 AI 里写进 `CalculationBase`（她真抽牌，原版历史里没有她自己的抽牌记录）。
5. 华丽收场的「附魔王室认证」在开战时给卡组实例附魔（走 `Enchant` 表，与储君那套同路）。

---

## 9. 自检清单

- [x] 三构建 0 错误（`-p:Sts2Target=111` / `=113` / `=111 -p:PhoneBuild=1`）
- [x] `install-mod.bat` → `[verify] 两份实现的版本串都是 v0.2.1064 OK`
- [x] `docs\plans\changelog-history.md` 记一条
- [ ] 实机：第 1 回合速行者+ / 背刺；打攻击牌 ⇒ 她丢 1 抽 1；抽牌堆见底 ⇒ 打出华丽收场

---

## 10. 第 2 轮口径（用户 2026-12-03，逐字）

> 1.把隐秘匕首删了吧，这玩意不太好，容易给华丽丢了
> 2.只对被她锁定的玩家生效
> 3.前两回合每回合回2费，第三回合开始因为佩尔的肉变成每回合3费。除了第一回合以外（因为有蛇之戒指第一回合会抽五），每回合抽3
> 4.让他的弃牌和抽牌能正常触发奇巧、绷带与速行者
> 5.谋杀的伤害计算她的所有抽牌

落地：

1. **隐秘匕首（`HiddenDaggers`）从卡组删除** ⇒ 卡组 24 → **23 张**，`Deck()` / `DrawOrder()` / `DiscardPriority()`
   三处同步删掉；AI 价值序里那条也删掉。
2. 「本能反应」确认按**单体**实现（只数被她锁定的那位玩家的攻击牌），代码本来就是这个口径。
3. **能量 / 抽牌写死**（`CharBossMonster.PrepareTurn` 里只对华丽猎生效）：
   第 1、2 回合 2 费；第 3 回合起 3 费（佩尔的肉）；抽牌第 1 回合 5 张（蛇之戒指）、之后每回合 3 张。
4. **抽 / 弃现在真的走钩子**（`BossPiles.DrawWithHooks` / `DiscardOneByPriorityWithHooks`）：
   · 抽：`CombatManager.History.CardDrawn` + `Hook.AfterCardDrawn` + 她自己的遗物钩子 ⇒ **速行者**正常触发；
   · 弃：`Hook.AfterCardDiscarded` + 她自己的遗物钩子 ⇒ **绷带**正常给格挡；
   · 带 `CardKeyword.Sly` 的牌被丢弃 ⇒ `CardCmd.AutoPlay(..., AutoPlayType.SlyDiscard)` ⇒ **奇巧**正常自动打出。
5. **谋杀**加伤改成读战斗历史里「`CardDrawnEntry.Actor == 她`」的**全部条数**（回合起手 + 本能反应 + 她自己牌抽的都在里面）。
---

## 11. 第 3 轮口径（用户 2026-12-03）

> 这抽上来的逃脱计划为什么不出？另外抽牌堆和弃牌堆用原版的贴图，不要自己创造

1. **抽牌牌平时照常打**：`杂技(1费抽3) → 后空翻(1费抽2) → 逃脱计划(0费抽1) → 早有准备(0费抽1弃1)`。
   只有当「手里有华丽收场 **且** 抽牌堆 ≤ 8 张」时才进入「凑华丽」的判断：
   算得出「打完见底 + 还剩能量打华丽收场」就打，算不出来**整组留着**（这就是设计稿说的「选择出或者不出」）。
2. **牌堆按钮改用原版场景**：`NDrawPileButton` / `NDiscardPileButton`（基类 `NCombatCardPile`）的
   `SceneFilePath` → 实例化 → `Initialize(她的影子玩家)`；贴图 / 计数 / 点击全走原版。

---

## 12. 第 4 轮口径（用户 2026-12-03，收尾三件事 → v0.2.1065）

> 1. 牌堆按钮的数字要实时刷新（根因：我们自己 new 的 Godot 节点收不到 `_Process`
>    改成由 `BossFrameTickPatch` 每帧驱动 `BossPileButtons`，见报告 §4.1）；
> 2. 抽牌堆图标再往左挪一些（`LayoutAround` 里给左边单独加大偏移，见 §4.2）；
> 3. 顺带在实机日志里确认一次「这一手会抽到的牌」预览。

落地：

1. **数字实时刷新**：`PileWidget` 新增 `TickFrame()`（原 `_Process` 的全部内容），
   `BossPileButtons` 新增 `TickFor(boss)`；`BossFrameTick.Tick` 的**每帧段**对 `everyBoss` 逐个调用。
   数字一变打一行 `牌堆按钮：数字刷新 抽=N 弃=M`（本场前 5 次）。
   ⇒ 与 §6 的实现口径一致，只是把驱动源从「Godot `_Process`」换成「项目自己的 Harmony 帧驱动」
   （这条教训在本项目反复出现：`TimeWarpFx` / `BossHandPanel.OnFrame` 都是同一个坑）。
2. **抽牌堆再往左**：`LayoutAround` 两侧改成各自独立偏移 —— 弃牌堆 `cx + 62` 不动，
   抽牌堆 `cx - (62 + 44) - 宽度`。
3. **预览抽牌的日志**：`NotePeek` 改成**每手都打一行**（没有抽牌牌时也写一行），同内容不重复打。
   ⚠ 这不是新增功能（§9 第 ⑯ 条早就画了暗卡），只是让它在日志里**可被确认** ——
   v0.2.1064 的实机全停在第 1 回合（计划固定 速行者+ → 背刺，抽 0 张），那条日志一次都没出现过。
   取值前提已在真实日志里对上：`牌堆：抽牌堆已按设计顺序排好（23 张）` 的头部与
   `手牌 5 张 [...]` 完全一致 ⇒ `DrawPile.Cards[0]` 就是下一张会抽到的牌。

---

## 13. 第 5 轮口径（用户 2026-12-03，五件事 → v0.2.1066）

> 1. 翻越撑击、连续反弹、铭记死亡**在手牌内**就要显示其攻击意图；如果是**没有费并且本回合不会出**的牌，
>    显示的意图应该是**虚的**（类似抉择储第一回合天际钻头的意图，显示伤害但**不被薄荷尖塔计算**）
>    （不过玩家如果再出攻击牌，就会因为这张牌被丢弃而打出造成伤害）。
> 2. 当逃脱计划会抽到偏折的时候，偏折**不会被显示为要打出**，但如果再打一张攻击牌让她真的把偏折抽上来就正常了。
> 3. **速行者有的时候不会触发**（在触发她的特殊效果时）。
> 4. **全难度升级谋杀**，**提高谋杀的出手优先级**，**降低它被丢弃的优先级（降到 0）**。
> 5. 可以打出华丽的**窗口有点儿少**：早有准备抽 1 / 后空翻抽 2 / 杂技抽 3 的组合能覆盖 1～6 抽，
>    所以华丽应该六种情况都打得出，实际只有三种。

落地（逐条对代码）：

| # | 改法 | 文件 |
|---|---|---|
| ①② | 新增 `CharBossMonster.HollowPlays`（**只画不发布**的「虚意图」）＋ `PlannedPlay.HollowIntent`；手牌栏把 `Plan → DisplayPlays → HollowPlays` 依次当「这一格显示什么」的来源，虚意图的意图行压淡到 alpha 0.5、牌面压暗 | `Monsters/CharBossMonster.cs`、`Core/BossPlanner.cs`、`UI/BossHandPanel.cs`、`UI/BossHandCard.cs` |
| ①② | 哪些牌进 `HollowPlays`：① 手里的**奇巧/Sly 攻击牌**（`FLICK_FLACK` / `RICOCHET` / `MEMENTO_MORI`）且不在本回合计划里；② 这一手**会抽到的牌**（`NotePeek` 那份）。每回合随计划重算 | `Core/GrandFinaleSilentBrain.cs`（`NoteHollowPlays` / `AddHollow`） |
| ② | 预览里的牌**真被抽上来**之后不再当预览画一遍（`BossHandUi` 去重） | `UI/BossHandUi.cs` |
| ③ | 速行者补跑：原版 `SpeedsterPower.AfterCardDrawn` 只在 `CurrentSide == 她的 Side` 时结算，而本能反应在**玩家回合**抽牌 ⇒ 按互补条件自己结算一份（`Amount` 点群伤，`ForceRelativeSide` 读 `HittableEnemies`） | `Core/BossPiles.cs`（`GrantSpeedsterDamage`） |
| ④ | 谋杀：建卡组时**无条件升级**（全难度）；`PlayOrder` 提到第 3 位；`DiscardPriority` 8 → **0** | `Core/GrandFinaleSilentScript.cs`、`Core/GrandFinaleSilentBrain.cs`、`Core/BossDefs.cs`（注释） |
| ⑤ | 「凑华丽」从贪心改成**子集搜索**（≤32 组合，挑「够抽空 + 付得起」里最省能量的那组） | `Core/GrandFinaleSilentBrain.cs`（`TryPlanGrandFinaleDraws`） |

关键结论（免得下个人重推）：
- **华丽收场是最高优先级的出牌**（v0.2.1068）：规划顺序是 ②抽牌堆为空→打华丽 / ③凑华丽→打华丽，
  这两段都排在 ④价值序（谋杀在其中）**之前**；而且两处**都不早返回** —— 打完华丽还要继续花剩下的能量，
  否则「抽牌堆恰好为空」时她只打一张 0 费的华丽收场、把 2 费的谋杀+ 留在手里（用户报的就是这个）。
  反过来，华丽收场已经打出去时**不要**再打抽牌牌（牌堆刚空，抽只会在弃牌堆里翻）。
- **速行者的完整触发条件**（v0.2.1069 定死，别再漏抄）：
  `!fromHandDraw && card.Owner.Creature == Owner && CurrentSide == 她的 Side`。
  对影子玩家来说后两条要我们自己补（`BossPiles.GrantSpeedsterDamage`，与原版条件互补）：
  - **回合起手的手牌刷新不算**（那次抽牌传的是 `fromHandDraw: true`，原版明确不给）；
  - 「**本能反应**」的抽牌算（玩家回合、`fromHandDraw = false`）⇒ 她丢 1 抽 1 时那次抽牌打 3 点；
  - 她在自己回合里用抽牌卡抽的由**原版**结算（意图里另有 `3×N` 群伤提示）。
- **「虚意图」不进原版意图表**不是靠开关，而是靠「它不在 `Plan` / `DisplayPlays` 里」——
  `PublishVanillaIntents` 只发那两份 ⇒ 薄荷尖塔读 `NextMove.Intents` 自然统计不到
  （与抉择储天际钻头预告同一个做法）。
- 华丽收场本体 **0 费 / 60 群伤**，`IsPlayable` 要求**抽牌堆为空** ⇒ 凑华丽只有两个硬条件：
  「抽数 ≥ 抽牌堆剩余」「抽牌牌的费用 ≤ 当前能量」。
- 谋杀本体 **3 费**（升级只降到 **2 费**，`OnUpgrade` = `EnergyCost.UpgradeBy(-1)`，**不改伤害公式**）、
  伤害 = `CalculationBase(1) + ExtraDamage(1) × 她本场抽到的张数`
  （`CalculatedVar.Calculate` 的公式；倍率数的是 `CardDrawnEntry.Actor == 她的生物`，
  而她的抽牌全部由 `BossPiles.FireDrawn` 写进历史 ⇒ **原版公式已经完整**）。
  ⚠ **绝对不要**再往 `CalculationBase` 里写总伤害 —— 那是双重计数，
  v0.2.1064~1066 就因为这个显示成 `1 + 2N`（抽 18 张显示 37 点），v0.2.1067 已删掉那次写入。

