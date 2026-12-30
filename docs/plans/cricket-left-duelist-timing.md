# 斗蛐蛐：左边（先手）斗士的「格挡时机」与「本回合减力时长」对齐正常玩家

> 状态：**已实现（v0.2.1740）**，本地已装，等用户实机复测。
> 用户原话（2026-12-30）：
> 「使用斗蛐蛐模组斗蛐蛐时，炼药猎的格挡消失时间和本回合减少敌方力量的持续时间不正确。
> 当角色 boss 在斗蛐蛐模式中处于左边（先手）时，其格挡消失时间和施加的负面效果持续时间应当与正常玩家的
> 时机和时间相同（平时和斗蛐蛐在右边即后手时不变）」

## 1. 斗蛐蛐的时间轴（反编译 `CricketFight.dll` 0.5.25 + `sts2.dll` 0.115）

- 两只斗士都在 `CombatSide.Enemy`，谁是先手只看 `DuelSlot`（`DuelSide.Left` 先出手）。
  一轮 = 原版一个**敌方侧回合**（左出一招 → 右出一招）+ 玩家侧秒结束（`CricketOverlay` 里 `PlayerCmd.EndTurn`）。
- **格挡**：原版「回合开始清格挡」在 `Creature.AfterTurnStart`（`StartTurn` 里对当前侧每只生物调），
  斗蛐蛐用 `BlockClearTimingPatch`（前缀 `Creature.AfterTurnStart`，条件 `side == Enemy && IsDuelist`）
  **把斗士这一下整段跳过**，改在 `MonsterMovePatch`（前缀 `MonsterModel.PerformMove`）里
  「**每只斗士出手前**清自己的格挡」。
  ⚠ 但 `StartTurn` 里紧接着的 `Hook.AfterBlockCleared` **照样派发**（它不看有没有真清过）。
  「下一回合格挡」那类效果就挂在这里（反编译：`ToricToughnessPower` / `BlockNextTurnPower` 都是
  `AfterBlockCleared(creature)` 里 `GainBlock`）。
- **本回合减力量**：`TemporaryStrengthPower.AfterSideTurnEnd` 判 `participants.Contains(Owner)` 就到期
  ⇒ 两只斗士同侧 ⇒ 敌方回合末两只都在表里。斗蛐蛐自己的延迟机制（`CricketArena.NotePowerApplied`，
  挂 `PowerCmd.Apply` 后置；`DeferredDurationTickPatch` / `DeferredPoisonTickPatch` 消费）只管
  虚弱/易伤/脆弱/中毒/沙坑这几类，**不管 `TemporaryStrengthPower`**，且它的判据是
  `施加者与目标分属左右 && HasActedThisRound(target)`。

## 2. 两个 bug

### ① 左边（先手）的格挡：刚发出来就被抹掉

敌方侧回合一开始就派发 `AfterBlockCleared` ⇒ 坚韧/下一回合格挡 **+12**；紧接着（同一秒）
她自己的「出手前清格挡」把**这笔新格挡连同她手上原有的**一起清掉。

日志实证（v0.2.1739，炼药猎在 **Left**，对手腐化之心在 Right）：

```
16:57:32 效果追踪 BLK SILENT_BREWER_BOSS +12（原格挡 76）      ← AfterBlockCleared（坚韧 ×2）
16:57:32 效果追踪 BLK SILENT_BREWER_BOSS +12（原格挡 88）
16:57:33 敌方行动入口：PlayPlannedCards（第 5 回合）
16:57:34 喝药结果：CLARITY ⇒ 她=炼药猎 518/550 格挡 0          ← 已经清空
```

右边（后手）为什么「看起来对」：同样的发放发生在**这一轮开头**，而她的「出手前清挡」在
**对面打完之后**才发生 ⇒ 这笔格挡正好撑住对面的一次攻击，观感与正常玩家一致（用户：「后手不变」）。

### ② 先手施加的「本回合减力量」多撑一整轮

v0.2.1661（`CricketTemporaryDebuffPatch`）**无条件**跳过第一次到期。先手施加时，被上 debuff 的那位
**本回合还没出手** ⇒ 本来该在敌方回合末到期（vanilla 行为，与正常玩家一致）；无条件延后 ⇒
减力多撑了一整轮（日志：炼药猎（左）第 1 回合的尖啸 −6 到第 2 轮腐化之心攻击时还在）。

## 3. 修法（v0.2.1740）

| 文件 | 改动 |
|------|------|
| `src/Hooks/Patches/CricketLeftDuelistBlockTimingPatch.cs`（新） | ① `Hook.AfterBlockCleared` **前缀**：对 `SideOf == Left` 的斗士按原版规则先清掉上回合的格挡（`Hook.ShouldClearBlock`；壁垒/残影走 `Hook.AfterPreventingBlockClear`），随后原版的 `AfterBlockCleared` 监听者照常发新格挡；② `Hook.ShouldClearBlock` **前缀**：她这一轮已经清过 ⇒ 把斗蛐蛐那次「出手前清挡」跳过（每回合只放行一次） |
| `src/Hooks/Patches/CricketTemporaryDebuffPatch.cs` | 改成**施加时**判定：只有 `HasActedThisRound(target)`（= 施加者是后手/右边）才记进 `Deferred`，到期那一下才跳过；先手施加的一律交原版 |
| `src/Hooks/Core/CricketDuelCompat.cs` | 新增反射 `HasActedThisRound(Creature)`（斗蛐蛐私有静态）与 `DuelRoundNumber()`（与 `CricketArena.CurrentRoundNumber` 同口径 = 第一个 `Player` 的 `TurnNumber`），给我们自己「一轮只做一次」的记账用 |

不变的：正常对局 / 斗兽场 / 斗蛐蛐**右边（后手）** 一个字节都不改。

## 4. 日志（复测看这几行）

```
[CharBoss] 斗蛐蛐格挡：炼药猎（左边先手）回合开始 ⇒ 按原版清掉上回合的 76 点（清后=24 …）
[CharBoss] 斗蛐蛐格挡：炼药猎（左边先手）出手前的清格挡 **跳过**（她这一回合已经在回合开始时清过了，当前格挡 24）
[CharBoss] 斗蛐蛐临时减力：腐化之心 本回合已经出过手 ⇒ 刚上的那 6 点（PiercingWailPower）多撑一轮
[CharBoss] 斗蛐蛐临时减力：腐化之心 身上那 6 点（PiercingWailPower）先不还原 ⇒ 撑到它下一次出手之后
```

先手（左边）施加的减力**不再**出现「先不还原」那行 ⇒ 与正常玩家一致。

## 4.1 v0.2.1742：左边 Boss 的「回合结束」类遗物钩子改在**她出手结束时**结

用户 2026-12-30：「塔罗愚在左边时，奥利哈刚给的格挡刚给就消失」。

日志实证（v0.2.1741 那一局，塔罗愚在 **Left**、腐化之心在 Right）：

```
17:51:27 敌方回合结束派发（BeforeSideTurnEnd）：距我们上次回合收尾 +1062ms
17:51:27 效果追踪 BLK FOOL_TAROT_BOSS +6（原格挡 0）          ← 奥利哈钢（原版那条 BeforeSideTurnEnd）
17:51:28 斗蛐蛐格挡：愚者（左边先手）回合开始 ⇒ 按原版清掉上回合的 6 点（清后=0）
```

原版 `Orichalcum.BeforeSideTurnEnd` 派发在**敌方侧回合结束**；左边先出手 ⇒ 对面还要再动一次才到
那个时点 ⇒ 那 6 点格挡发出来时对面已经打完，紧接着她下一回合开始就被清掉。
正常玩家的「回合结束」正好在敌人动手**之前**。

修法（`src/Hooks/Patches/BossRelicHookBridge.cs`）：
- 新增 `IsCricketLeftBoss(boss)` / `IsCricketLeftBossRelic(relic)`（斗蛐蛐 + `DuelSide.Left`）；
- `FireSideTurnEnd`（在 `CharBossMonster` 回合收尾、**对面还没动手**时跑）对左边那只也生效
  （以前只对 `Def.FireBossRelicHooks = true` 的 Boss）；
- `BossRelicSuppressOrichalcum(VeryEarly)Patch` 对左边那只也压掉原版那次
  （`me.Block > 0 → return` 那道闸门保证不会发两次）。
- 右边（后手）时机本来就和原版一致 ⇒ 不动。

## 4.2 v0.2.1741：刀忍「我们谁也别还手」的诊断（未修，等日志）

用户：「刀忍在左侧时的特殊效果给予自己 1 层无实体而给予敌方 2 层无实体」，并澄清「敌方 = 斗蛐蛐对手」、
「自己那 1 层保持现状」（= 2 层被敌方侧回合结束扣掉的，符合预期）。
`LexBladeNinjaMechanics.GiveIntangible` 是「每个非怪玩家 +1 层、蕾忍自己 +2 层」，
对面斗士（Enemy 侧怪物）按代码一层都拿不到 ⇒ 那 2 层落在谁身上必须靠日志定性，已加三行诊断：
`·玩家分支`（每个目标的 名字/阵营/是否怪/NetId/是否影子/是否锁定）、`触发`、`·触发后全场无实体`。

## 4.3 v0.2.1743/1744：Ω 触发动画不再圈到自己（竞技场目标解析）+ 观者运行期补丁补重试

用户 2026-12-30：「欧米伽观的欧米伽触发时的动画怎么好像也攻击了她自己（虽然没对自己造成伤害，
类似之前无色储的炸弹）」。

反编译 A 版观者模组（3747526116）`WatcherMod.OmegaPower.AfterSideTurnEnd`：
`Flash()` → `WatcherCardVfx.PlayOmegaStrike(Owner)` → 等 0.55 秒 →
`CreatureCmd.Damage(ctx, combat.HittableEnemies, Amount, ValueProp(4), Owner)`；
而 `PlayOmegaStrike` 里是 `combatState.HittableEnemies.Select(CreatureBounds)` ——
**动画圈的就是那一刻的 `HittableEnemies`**。竞技场里两只都在 `CombatSide.Enemy`，而此刻
没有牌在结算（`BossActingDepth = 0`）、斗蛐蛐没有斗兽场的 `CurrentActorId`、`IsPerforming` 也已清
⇒ `ArenaCompat.CurrentActor` 返回 null ⇒ `get_HittableEnemies` 退回原版（双方斗士都在）
⇒ 她自己也被 Strike 圈一次；伤害那半被 `ArenaFriendlyFirePatch` 剔掉，所以只有演出
（与 v0.2.1689 无色储炸弹同源，见 `ArenaBombTargetPatch`）。

修法：
- `ArenaCompat` 新增**作用域版行动者** `PushActorHold/PopActorHold`，`CurrentActor` 先问它；
- `WatcherRuntimePatches.InstallOmegaStrikeTarget`（运行期补 `WatcherCardVfx.PlayOmegaStrike`）：
  竞技场里（`NoRealPlayers`）前后置压一个「owner 在行动」的作用域 ⇒ 竞技场那条
  `HittableEnemies` 前缀认得出行动者、只给对面那一侧 ⇒ Strike 动画只圈对面。
  正常对局不碰；B 版（3747492505）没有这个动画 ⇒ 自动跳过（并打一行日志）。
- v0.2.1744：`WatcherRuntimePatches.TryInstall()` 以前只在 BuildInfo 启动阶段被调一次，而那一刻
  观者程序集常常还没加载（`ModAssembly() == null` 直接 return）⇒ 那一局**整套**观者运行期补丁
  （神格不退 / 许愿 / 真言接管 / 斋戒 / 疾风连击 / 至纯之水 / Ω Strike）都没挂上。
  现在 `WatcherModPresence.Probe()` 探到观者程序集就立刻重试一次（`_installing` 重入闸门）。
  实机日志（v0.2.1744，18:14:45）：`神格不退：已挂上…` + `Ω 的 Strike 动画：已挂上 WatcherCardVfx.PlayOmegaStrike`。

## 4.4 v0.2.1747：竞技场友伤拦截「剔光时反而放行」⇒ Ω 打完对手后把自己打死

用户 2026-12-30：「欧米伽观击败心脏后，欧米伽观自己的欧米伽触发把自己打死了」。

链路：对手死后 `HittableEnemies` 退回原版 `Enemies`，里面**只剩她自己**；她的 Ω 在敌方侧回合结束
`CreatureCmd.Damage(ctx, HittableEnemies, 50, ValueProp(4), Owner)` ⇒ `ArenaFriendlyFirePatch`
把同阵营目标剔光（`keep.Count == 0`）—— 而它原来的判据是
`if (dropped == 0 || keep.Count == 0) return;`（当年怕造出空表）⇒ **整条放行** ⇒ 50 点砸回自己。

修法：只在 `dropped == 0` 时放行，其余一律把剔完的列表（**允许为空**）交回去。
反编译核对 `CreatureCmd.Damage` 核心重载对空表有显式分支（`targetList.Count == 0 → return results`），
且走到这里目标表已经定死（不再选目标）⇒ 不影响随机数消耗。

残留（未改）：`ColosseumArenaTargetingPatch.HittableEnemies` 在「没有别怪」时仍退回原版 ——
只影响「对所有敌人施加 debuff」这类非伤害效果（对面已死时会落到她自己身上），
动它会碰到空/非空随机数铁律，先记着。

## 4.5 v0.2.1748：左边 Boss 自己的「回合结束」钩子在她出手结束时结（如水格挡太晚）

用户 2026-12-30：「欧米伽观在左边时，如水给她格挡的时机过晚了」。
如水 = `WatcherMod.LikeWaterPower`（反编译）：
`BeforeSideTurnEnd` 里 `if (side == Owner.Side && Owner.Player != null && IsInStance<Calm>(Owner)) GainBlock(Amount)`。
与 v0.2.1742 奥利哈钢**同一个根因**（原版把 `BeforeSideTurnEnd` / `AfterSideTurnEnd` 派发在整轮末尾，
左边那位先出手 ⇒ 晚一拍），这一版做成通用的：

1. `Patches/CricketLeftBossTurnEndPatch.FireEarlyAsync`（由 `CharBossMonster` 回合收尾调用，紧跟奥利哈钢桥接
   与斗篷扣之后，此时对面还没动手）：把**她自己的**监听者（她的 `PowerModel`、影子玩家的 `RelicModel`、
   她自己的怪物模型）依次跑 `BeforeSideTurnEndVeryEarly` → `Early` → `BeforeSideTurnEnd` →
   `AfterSideTurnEnd` → `AfterSideTurnEndLate`，`side = Enemy`、`participants = [她的怪物生物 + 影子生物]`；
   一轮只跑一次（`FiredEarlyRound` 记回合号）。
2. 晚的那次派发：`Hook.BeforeSideTurnEnd` / `AfterSideTurnEnd` 前缀改成「包一层」
   （`_inWrapper` 重入闸门 + 反射 `Invoke` 原方法），期间在
   `Hook.IterateCombatHookListeners` **后置**上把她自己的监听者滤掉 ⇒ 不重复触发。
3. 奥利哈钢 / 斗篷扣本来就由 `BossRelicHookBridge.FireSideTurnEnd` /
   `CloakClaspPlays.RunAtTurnEnd` 在同一时点手动结 ⇒ 这两件遗物**不提前跑也不滤掉**（防止双份）。

只在斗蛐蛐 + `DuelSide.Left` + 我方角色 Boss 生效；右边（后手）/ 斗兽场 / 正常对局一个字节不改。

## 4.6 v0.2.1757：斗蛐蛐里「敌方有放血战就优先攻击他」

用户 2026-12-30：「斗蛐蛐时，若敌方有放血战，优先攻击他」。

集火优先级（`ArenaCompat.RankOf`：放血战 0 ＞ 观者 1 ＞ 愚者 2 ＞ 储君 3 ＞ 猎人 4 ＞ 机器人 5 ＞
战士 6 ＞ 其它角色 Boss 7 ＞ 原版怪 90 ＞ 非怪物 95）早就写好了，但**斗蛐蛐这条路绕过了它**：

- `ArenaCompat.FocusTargetOf` 的斗蛐蛐分支（v0.2.1653 起）直接 `return fromCricket[0]`；
- `CricketDuelCompat.OpponentOf` 也是「对面 slot 里排第一的那只」。

而斗蛐蛐的对面 `DuelSlot` 可以是**一队**（反编译 `CricketArena`：`SpawnSquadAsync` / `AddMonsterAsync` /
`AdoptSummonedMinionsAsync` 同队收编、`LivingMembers()` 可能多只）⇒ 敌方有放血战时也可能一直在打旁边那只。

修法（新增 `ArenaCompat.PickPriorityTarget(IReadOnlyList<Creature>)`）：

1. `FocusTargetOf` 的斗蛐蛐分支：`PickPriorityTarget(fromCricket) ?? fromCricket[0]`；
2. `CricketDuelCompat.OpponentOf`：`PickPriorityTarget(list) ?? list[0]`
   ⇒ `ArenaCompat.OpponentOf` / `BossLockOn` / `AutoPlayTargetForRealPlayerPatch` / `ArenaShoveRedirectPatch`
   这些走「那只对手」的地方一起跟上；
3. `RankOf` 加一档「不是怪（影子玩家生物等）⇒ 95」，不让它们排到原版怪前面。

同优先级按 `CombatId` 小的取（两端/多帧一致）。斗兽场那条路本来就按 `RankOf` 选，本版不动。
新日志：`斗蛐蛐集火：<我方 Key> 对面有 N 只 ⇒ 按优先级挑 <目标>`（对面只有 1 只时不打）。

## 4.7 v0.2.1758：竞技场里「撕裂」被对手打也涨力量

用户 2026-12-30：「放血战的撕裂在斗蛐蛐时判定有问题吧，怎么敌方打他也加力量」。

反编译（`sts2_111/113/115` 三个版本一致）`RupturePower.AfterDamageReceived`：

```csharp
if (target == Owner && result.UnblockedDamage > 0 && CombatState.CurrentSide == Owner.Side)
    PowerCmd.Apply<StrengthPower>(choiceContext, Owner, Amount, Owner, null);
```

原版语义靠 `CurrentSide == Owner.Side` 表达「你自己的回合」。但竞技场里**两只斗士都在 `CombatSide.Enemy`**
（斗蛐蛐按 `DuelSlot` 分边、斗兽场按克隆方）⇒ 整轮 `CurrentSide` 都是 `Enemy` ⇒ 判据**恒真**
⇒ 对面那只打过来（不在他的回合）也照涨力量。日志实证（20:33，斗蛐蛐 放血战 vs 腐化之心）：
`带毒刺击：腐化之心 对 放血战 造成未格挡伤害 3` → 紧接着 `STRENGTH_POWER +1` 落在放血战身上。
（顺带：`BladesGrowth` / `BossDamagePredictor` 的伤害预览一直是按「只有自己回合内掉血才算」算的
⇒ 这一版把实机与预览对齐。）

修法：新增 `Patches/ArenaRuptureOwnTurnPatch`（`RupturePower.AfterDamageReceived` 前缀）：

1. 只在 `ArenaCompat.NoRealPlayers`（斗蛐蛐 / 斗兽场）里动手，正常对局一个字节不改；
2. 只看「目标是他 + 有未被格挡的伤害」那一档，其他情况一律交原版；
3. 「现在是谁在出手」问 `ArenaCompat.CurrentActor`（斗蛐蛐 `CricketArena.IsPerforming`、
   斗兽场 `CurrentActorId`、牌在结算时 `BossCardSelector.ActingBoss`）：
   出手的是**他自己这只 Boss**（怪物生物 ↔ 影子玩家生物算同一只）⇒ 交原版照跑
   （`playedCards` 那套「由牌造成的掉血先记账、等牌打完再给力量」也保留）；
   是别人 ⇒ 前缀返回 false（不涨力量）；认不出谁在出手 ⇒ 也交原版（宁可不动）。

另一条：`RupturePower.BeforeCardPlayed` / `AfterCardPlayed` 的 `playedCards` 记账只在
`cardPlay.Card.Owner.Creature == Owner` 时发生 ⇒ 对手的牌不会被记进去 ⇒ 不需要改。

## 4.8 v0.2.1759：修 v0.2.1758 的回归 —— 心脏连击打两下就断

用户 2026-12-30：「怎么心脏的连击打放血战打了两下就没有了？后面的十几下呢？」

godot.log 里 CricketFight 自己报了：

```
[ERROR] [CricketFight] move BLOOD_SHOTS_MOVE of CORRUPT_HEART failed: System.NullReferenceException
   at MegaCrit.Sts2.Core.Hooks.Hook+<AfterDamageReceived>d__30.MoveNext_Patch1(…)
   at MegaCrit.Sts2.Core.Commands.CreatureCmd.Damage(…)
   at MegaCrit.Sts2.Core.Commands.Builders.AttackCommand.Execute(…)
   at Act4Heart.CorruptHeart.blod_shots_move(targets)
```

根因就是 §4.7 那个前缀：`return false` 跳过了原方法，**却没给 `__result` 赋值** ——
被跳过的 `RupturePower.AfterDamageReceived` 返回 `Task`，不赋值就是 **null**；
`Hook.AfterDamageReceived` 那条广播链 `await` 它 ⇒ 抛 NullReferenceException
⇒ 整条 `AttackCommand.Execute`（多段连击）当场中断 ⇒ 只有前面那 2 下（被完全格挡、
没进我们的分支）落地。`ECHO_MOVE` 也是同一处（同一次对局 godot.log 里有 4 条）。

修法：前缀签名加 `ref Task __result`，跳过时 `__result = Task.CompletedTask`。
（同一类隐患顺手全库扫了一遍：`.tmp/audit-prefix-result.py` —— 其余 7 处「`return false` 不给
`__result`」的被跳方法全是 `void`（`ScaleMonsterHpForMultiplayer` / `PlayerCmd.EndTurn` /
`PickRelicLocally` / `UpdateVfxAndMusic` / `UpdateTrack` / `RemoveCardFromQueueForExecution` /
我们自己的 `Logger.Log`）⇒ 不需要 `__result`，只有本处是 `Task`。）

## 4.9 v0.2.1760：右边（后手）的「下一回合格挡」改在她自己出手那一刻结（自成型黏土「晚一回合」）

用户 2026-12-30：「斗蛐蛐时放血战的自成型黏土给格挡的时间好像晚了一回合」。

反编译两处：

1. 原版 `CombatManager.StartTurn` 对**每个开始回合的生物**无条件派一次
   `Hook.AfterBlockCleared(combatState, creature)`（不看它到底清没清格挡）。
   `SelfFormingClayPower` / `ToricToughnessPower` / `BlockNextTurnPower` 都挂在这个钩子上，
   `SelfFormingClayPower.AfterBlockCleared` = `if (creature == Owner) { GainBlock(Amount); Remove(self); }`。
2. 斗蛐蛐 `BlockClearTimingPatch` 整段跳过 `Creature.AfterTurnStart`（原版那次清挡），
   改由 `Patches.MonsterMovePatch` 在**每只斗士出手前** `ShouldClearBlock → LoseBlockInternal`，
   **并且不派 `AfterBlockCleared`** ⇒ 「清格挡」与「`AfterBlockCleared` 派发」对不上：
   - **左边（先手）**：出手前清挡就在回合开始那一刻 ⇒ 两者本来就对齐（v0.2.1740 把那次清挡补成「回合开始清」）；
   - **右边（后手）**：清挡在**对面打完、她自己要出手之前**，而 `AfterBlockCleared` 在**回合刚开始**
     ⇒ 黏土给的格挡提前发下来：先在对面打她时被吃掉，对面这轮没打人的话就**白给**
     （日志 20:48:59：`+48（原格挡 11）` → 心脏这轮不是攻击 → 20:49:01 她自己出手前被清成 0）。

修法（`Patches/CricketRightDuelistNextTurnBlockPatch`，只动**右边**那只、只动我们自己的 Boss）：

1. `Hook.AfterBlockCleared` **前缀**：斗蛐蛐 + `SideOf == 1` ⇒ 记进 `Deferred`、这次不派，
   `__result = Task.CompletedTask`（⚠ 跳过 `Task` 方法必须给返回值 —— v0.2.1759 的教训）；
2. `CharBossMonster` 敌方行动入口、**回合开始钩子之前**调 `FireDeferredAsync`：
   此刻斗蛐蛐已经把她出手前的格挡清完 ⇒ `await Hook.AfterBlockCleared(combat, creature)`
   ⇒ 黏土 / 坚韧 / 下一回合格挡就在她出手那一刻到手，撑过她这一轮 + 下一轮对面那波攻击
   （与玩家「清格挡 → 发下一回合格挡 → 回合开始钩子」同一顺序）；
3. 她那会儿格挡是 0（没东西可清）也照派 —— 原版 `StartTurn` 同样无条件派，否则这一轮的黏土就丢了。

⚠ 正常对局 / 斗兽场 / 左边（先手）/ 原版怪斗士 一个字节不改。
新日志：`斗蛐蛐格挡：<谁>（右边后手）回合开始那次「清格挡之后」先挂起` /
`… 出手前把「清格挡之后」那一笔补派回来`。

## 4.10 v0.2.1761：修 v0.2.1760 的回归 —— 自成型黏土完全不结算

用户 2026-12-30：「？自成型粘土怎么直接不结算了」。

日志实证（20:58）：`…回合开始那次「清格挡之后」先挂起` 与 `…出手前把那一笔补派回来` 都打了，
但**没有一格挡发下来**。原因很直接：补派走的就是同一个 `Hook.AfterBlockCleared`，
被**本类自己的前缀再拦一次**（又一次挂起 + `return false`）⇒ 永远派不出去。

修法：加「这次派发是我们自己补的」闸门 `_passthrough`：

```csharp
Task dispatch;
_passthrough++;                                  // 只在同步那一下放行（前缀就是在这一刻跑的）
try { dispatch = Hook.AfterBlockCleared(combat, creature); }
finally { _passthrough--; }
await dispatch;                                  // await 期间不放开，别人照旧被拦
```

前缀第一行 `if (_passthrough > 0) return true;`。

## 5. 待用户复测

1. 炼药猎在**左边**：她回合开始时先把上回合格挡清掉，然后坚韧/下一回合格挡**留在她身上**（不再瞬间消失）。
2. 炼药猎在**左边**放尖啸：腐化之心只在这一个回合里吃 −6，下一轮攻击时力量已还原。
3. 炼药猎在**右边**：两者观感都不变。
4. 斗蛐蛐里敌方是**一队且含放血战**：我方 Boss 的单体攻击/锁定都先落到放血战身上
   （日志 `斗蛐蛐集火：… 对面有 N 只 ⇒ 按优先级挑 …`）；放血战死后自动换下一只。
5. 斗蛐蛐里放血战 vs 会打人的对手：**对手打他不涨力量**（日志 `竞技场撕裂：… 不涨力量`），
   他自己回合里「血墙 / 烙印 / 突破」自伤时照旧每笔涨 1 点。
6. 腐化之心的**多段连击**（`BLOOD_SHOTS_MOVE` / `ECHO_MOVE`）要打满全段，godot.log 里
   不再出现 `move … of CORRUPT_HEART failed: System.NullReferenceException`。
7. 斗蛐蛐里放血战在**右边（后手）**：黏土（以及坚韧这类「下一回合格挡」）给的格挡在她**自己出手时**
   到手（日志 `… 出手前把「清格挡之后」那一笔补派回来`），不再出现「回合刚开始发一大笔、她出手前被清成 0」。
