# 斗兽场：仪式兽「前两回合都是第 1 回合意图」+ 两处「墙钟决定战斗状态」+ 轰击储提前进二阶段

> 代码落在 v0.2.1195 源码之后（版本号由用户改）。三处改动：
> ① `ArenaVanillaMoveDedupPatch` 的去重判据（回合窗口）②`BossHookBridge.RunModelHook` 的 1.5 秒上限
> ③`CombatSidePatches._realPlayerAutoPlays` 的 3 秒过期。全部仍然是「竞技场/记账」范畴，
> 普通对局行为不变。

## 0. 证据来源（只读）| 类型 | 位置 |
|---|---|
| 实机日志 | `%APPDATA%\SlayTheSpire2\logs\mod_log.txt` 第 57428 行起（23:24:59 载入 **v0.2.1195**，307 个补丁目标）与 `godot.log` 同场 |
| 反编译 | `sts2_113`：`MonsterModel.PerformMove` / `MonsterModel.RollMove` / `MonsterMoveStateMachine.FindNextMoveState` / `MoveState` / `CombatManager.StartTurn` / `Creature.TakeTurn`；**mvm**（工坊 `3776808522\mvm.dll`）：`MonsterPersonalBlock_TakeTurnPatch` / `MonsterVsMonsterOrchestratorPatch.<TakeMonsterTurnWithPersonalBlock>d__18` |

## 1. 仪式兽重复第 1 回合意图 —— 根因（是我们放过的，不是原版没推进）

### 1.1 状态机事实（反编译）

```
CeremonialBeast.GenerateMoveStateMachine :983-1004
    STAMP_MOVE.FollowUpState = PLOW_MOVE        // 第 1 招 → 第 2 招
    PLOW_MOVE.FollowUpState  = PLOW_MOVE        // 自循环（二阶段靠 SetStunned 打断）
    StampMove 里 PowerCmd.Apply<PlowPower>(owner, PlowAmount)   // :689 ← 只有 STAMP 挂犁
MonsterMoveStateMachine.FindNextMoveState :85
    if (!_performedFirstMove && _currentState.IsMove) return;   // 第一次 RollMove **不转移**
MonsterModel.PerformMove :275-286
    move.PerformMove(targets) → MoveStateMachine.OnMovePerformed(move)  // 只有它把 _performedFirstMove 置 true
MonsterModel.RollMove :722
    NextMove = MoveStateMachine.RollMove(...)                   // 换招只在这里发生
```

`RollMove` 在「每回合玩家侧开始」时对**每只怪**调一次（`CombatManager.StartTurn` →
`Enemy.PrepareForNextTurn` → `Creature.RollMove`）。⇒ 正常节奏：**每回合一 Roll、一 Perform**。

### 1.2 斗兽场把「一个回合」派了两次

`mvm` 的 `MonsterPersonalBlock_TakeTurnPatch` 把 `Creature.TakeTurn` 整段换成
`TakeMonsterTurnWithPersonalBlock`，而后者**只调 `PerformMove()`、完全不调 `RollMove`**
（`.tmp/mvmdump/.../MonsterVsMonsterOrchestratorPatch.cs:129-148`）。所以斗兽场里
「换招」只可能来自原版那条 `CombatManager.StartTurn` 的 RollMove 循环。

日志实证（同一场「轰击储 vs 仪式兽」，第 57428 行之后）：

```
23:26:04  竞技场模式：斗兽场判据成立（… 怪物=2 …）          ← 闸门早在打斗前 14 秒就开了
godot.log  Monster CEREMONIAL_BEAST performing move STAMP_MOVE   ← 第 1 次
23:26:20  竞技场回合推进：1 → 2                              ← ★ 我们的补丁把回合号 +1
godot.log  Monster CEREMONIAL_BEAST performing move STAMP_MOVE   ← 第 2 次（同一个意图）
23:26:21  仪式兽的「犁」被重复叠到 320（原版应为 160）        ← 铁证：STAMP 执行了两遍
23:26:22  REGENT_BOSS：第 1 回合的行动被**重复派发**了 ⇒ 这一手整手跳过   ← 同一时刻她也被重复派发
23:26:22  竞技场回合推进：原版自己已经推进（2 → 3）
godot.log  Monster CEREMONIAL_BEAST performing move PLOW_MOVE（其后每回合一次，共 6 次）
```

- 全场 **7 个玩家回合**（`回合准备完成（第 1…7 回合）`），仪式兽 **8 次 PerformMove**：
  `STAMP, STAMP, PLOW×6` ⇒ **只有第 1 回合被派了两次**，之后是正常的一回合一次。
- `PlowPower` 是 `StackType.Counter`，只有 `StampMove` 给它加 `PlowAmount`（160）
  ⇒ 320 **只可能**是 STAMP 执行了两遍（PLOW 不碰它）。
- 全场**没有一行** `被重复派发 ⇒ 跳过这一次`（`Select-String '被重复派发'` 只命中她自己那一条
  与她自己的日志风格一致的那行 —— 仪式兽一条都没有）⇒ **是我们的去重补丁没拦住，不是原版没推进**。
  原版后来照样从 STAMP 走到了 PLOW（第 3 次 PerformMove 起都是 PLOW），状态机是好的。

### 1.3 为什么没拦住

去重键是 `(CombatId, RoundNumber, StateId)`。而 `ColosseumRoundAdvancePatch` 在
`EndEnemyTurn` 收尾时就 `RoundNumber++` —— 那一刻**正落在「同一个怪物回合的两次派发之间」**：

```
[玩家回合 1 开始 → RollMove(STAMP)]  → 敌人回合#1 → PerformMove(STAMP)   RoundNumber=1  记为 (id,1,STAMP)
                                    → EndEnemyTurn 收尾 ⇒ 我们的补丁 RoundNumber=2
                                    → 敌人回合#2（mvm 重派）→ PerformMove(STAMP)  RoundNumber=2 ⇒ 键不同 ⇒ 放行 ⇒ 又拍一次
[玩家回合 2 开始 → RollMove 终于转移] → PerformMove(PLOW) ……
```

⇒ 用户看到的正是「第 1、2 回合都在用第 1 回合那套意图」，之后才正常。
**去重补丁与回合推进补丁的判据互相打架 —— 与用户此前的怀疑方向一致，但方向相反：
不是「把该推的误当重复」，而是「把该拦的误当新回合」。**

## 2. 改法（A）：回合号 → 「回合窗口」epoch

`RoundNumber` 是**我们自己在修**的、会在一个怪物回合内部被改的坏判据。改用只由
**真实回合边界**推进的窗口序号：

| 窗口推进信号 | 为什么它可靠 |
|---|---|
| `Hook.AfterPlayerTurnStart` 后缀 | 每个玩家回合开始一次，原版/斗兽场都派发（`ColosseumRoundAdvancePatch` 早就靠它） |
| `MonsterModel.RollMove` 前缀 | 换招的唯一入口（§1.1）；谁换招谁开新窗口，天然「新招不算重复」 |

键变成 `(CombatId, epoch, StateId)`：同一窗口内同一只怪的同一招只执行一次；
换窗口（换回合或换招）自动作废，**不需要任何墙钟**。

这正是「一回合一次行动」的严格化：`RoundNumber` 不再是判据，所以
① 我们的回合推进补丁夹在两次派发中间也不会漏拦；② 反过来也不会把新回合的合法重招误拦
（`PLOW → PLOW` 自循环靠 epoch 换窗口放行）。

## 3. 改法（B1）：回合开始钩子链上的两处墙钟

用户指的「等 3 秒就放弃」其实有**两处**，都在「她的回合开始钩子」这条链上，一起改：
**两处都会让她在钩子还没跑完的时候就开始打牌** ⇒ 迟到的钩子插进她的牌中间 ⇒ 随机消耗顺序/段数分叉。

| # | 位置 | 原来 | 现在 |
|---|---|---|---|
| ① | `BossHookBridge.RunModelHook`（单条遗物/能力钩子） | `Task.WhenAny(task, Task.Delay(HookTimeoutMs=1500))` | `BossHookBridge.WaitSettledAsync` |
| ② | `CharBossMonster.PlayPlannedCards`（整条 `FireTurnStart` 链） | `Task.WhenAny(turnStartTask, Task.Delay(3000))` | 同一个 `WaitSettledAsync` |

判据（与 v0.2.1195 的 `CharBossMonster.WaitPlaySettledAsync` 同构，**没有一处是「等了多久」**）：

1. `task.IsCompleted` ⇒ 钩子自己收尾了（循环自然结束，异常照旧冒出来）；
2. 影子玩家（她）已死 / 已不在场上 ⇒ 放弃；
3. `CombatManager.DebugOnlyGetState() == null`（战斗结束）⇒ 放弃；
4. 最后退路：`CharBossMonster.CombatProgressFingerprint()` 连续 45 组（每组 10 次采样）零变化 ⇒ 放弃。

`Task.Delay(100ms)` 只当**采样间隔**，不参与任何判断（v0.2.1195 同一口径）。
日志文本：`{kind} {name} 的 {hook} 等不到收尾 ⇒ {判据}`（判据是四个固定字面量之一），
两端逐字可比；「等不到收尾」这一类总计 ≤8 行。

## 4. 改法（B2）：`CombatSidePatches` 的 AutoPlay 登记去掉 3 秒墙钟

`_realPlayerAutoPlays`（`CardCmd.AutoPlay` 入口登记、很多分支等不到
`Hook.AfterCardPlayed`）从 `Dictionary<object,double>`（秒）改成
`Dictionary<object,int>`（**登记时的 `CombatState.RoundNumber`**）：

- `PruneAutoPlays()` 只做「不是本轮登记的 ⇒ 摘掉」，**彻底没有墙钟**；
- 已有的 `PopRealPlayerCard`（`Hook.AfterCardPlayed`）和
  `ClearAutoPlaysOnBossPlay()`（她开始出牌）两条事件清理保持不变，仍然先于换轮生效；
- 一条牌不可能跨回合结算 ⇒ 换轮作废语义正确；`> 32 条 ⇒ 清空` 的兜底保留。

## 5. 风险

- **去重补丁会不会让仪式兽变成双倍行动**：不会。新键比旧键**更严**（旧的按回合号分组，
  新的按回合窗口分组，而回合窗口只会在旧回合同样会换的时刻或更早换）。
  唯一「新放行」的情形是旧实现会误拦的那种（回合号卡死/被我们跳号时，新回合的重招）
  —— 那正是原版语义。
- **万一窗口推进信号同一回合都没来**（理论上要 `AfterPlayerTurnStart` 与 `RollMove` 同时缺席）：
  那一回合它的重招会被当成重复跳过 —— 少一次行动，而不是多一次；且此时整场回合本身也没前进。
- **B1 的 45 组采样**：只是「这段时间游戏状态一个字节没变」才放弃，两端判据同构；
  真的卡死时不再 1.5 秒自救（宁可等，也不两端分叉）。
- **B2 的换轮作废**：同一回合内的残留仍靠「她开始出牌时清空」处理（v0.2.531 起就有）。

## 6. 编译

```
tools\dotnet\dotnet.exe build src\CharacterBosses.csproj -c Release -p:Sts2Target=111   → 0 个错误（202 警告，均为既有）
tools\dotnet\dotnet.exe build src\CharacterBosses.csproj -c Release -p:Sts2Target=113   → 0 个错误（227 警告，均为既有）
```

## 7. 待实机复验的日志行（每类 ≤8 行）

```
[CharBoss] 斗兽场：CEREMONIAL_BEAST 在第 N 个回合窗口（RoundNumber=M）的「STAMP_MOVE」被重复派发 ⇒ 跳过这一次（原版怪不再双倍行动）
[CharBoss] 真人玩家自动出牌登记作废 N 条（登记在第 A 轮、现在是第 B 轮 ⇒ 换轮即失效，不再用墙钟）⇒「可命中敌人」恢复翻成玩家侧
[CharBoss] 回合开始钩子等不到收尾 ⇒ 她已死亡 / 战斗已结束 / 45 组采样的战斗进度一个字节都没变（这个钩子不可能再结算）（不再等它，继续这一回合）
```

预期：仪式兽 `godot.log` 里 **STAMP_MOVE 只出现一次**，第 2 回合起是 `PLOW_MOVE`；
「仪式兽的「犁」被重复叠到 …」那行**不再出现**（犁恒为 160，`ArenaCeremonialBeastPlowPatch` 退化成空转保险）。

## 8. 追加：轰击储「比仪式兽先醒」（优先级最高的那条）

### 8.1 到底是哪条路径把她唤醒的（日志锁死）

v0.2.1195，同一场「轰击储 vs 仪式兽」（`mod_log.txt`）：

```
23:26:38 轰击储：等不到野兽咆哮 ⇒ 兜底唤醒（她的回合=5、打轰击回合=1、已空 4 回合 > 3）
23:26:38 环绕轨道：等不到野兽咆哮（打完轰击后已空 4 回合） ⇒ **立刻进入二阶段**（她的回合=5、WakeTurn=6）
23:26:57 轰击储：等不到野兽咆哮 ⇒ 兜底唤醒（她的回合=7、打轰击回合=1、已空 6 回合 > 3）   ← 她阵亡、Reset 清 0 后又跑一遍
```

而**整场没有一行** `仪式兽使用了「野兽咆哮」`（`godot.log` 里那一场也只有 `STAMP×2 + PLOW×6`），
当时仪式兽 HP 195/292、犁 160、还在 PLOW 阶段 ⇒ **`ArenaWakeFallbackIfStalled` 就是元凶**。
（对照：20:57:21 那场走的是正路 —— `仪式兽使用了「野兽咆哮」（stateId=BEAST_CRY_MOVE）⇒ 通知轰击储进二阶段`。）

### 8.2 改法

`BossOrbitalBombardPower.ArenaWakeFallbackIfStalled` 改成**纯同步状态 + 只在二阶段之后**：

1. 场上找得到原版 `CeremonialBeast`（死了/没有 ⇒ 不兜底）；
2. 它**必须** `IsInSecondPhase == true`（反编译：全类只在 `SetStunned()` 置 true，唯一调用者是
   `PlowPower.AfterDamageReceived`）；**还没进二阶段 ⇒ 绝不唤醒**，只记一行
   `轰击储：仪式兽还没进二阶段 ⇒ 不兜底唤醒（等它的野兽咆哮）`（全局一次）；
3. 进二阶段之后再空过 `ArenaWakeFallbackAfterPhase2Rounds = 3` 个她的回合仍没有 `BEAST_CRY` ⇒ 才兜底
   （只救「它进了二阶段却卡在 STUN/CRY 之间」这种真卡死）。

`ArenaBombardPhase2Patch`（主路径）同步收紧：
`__instance` **必须是 `CeremonialBeast`**（以前只要求「不是我们自己的 Boss」= 竞技场里任何原版怪），
字符串从 `Contains("BEAST_CRY")` 改成 `StartsWith("BEAST_CRY")`。
核对：`BEAST_CRY` 在原版只出现于 `CeremonialBeast.cs:989`，mvm / Downfall 反编译里一次都没有 ⇒ 收紧不会漏。

### 8.3 复验日志行

```
[CharBoss] 轰击储：仪式兽还没进二阶段 ⇒ 不兜底唤醒（等它的野兽咆哮）        （全局一次）
[CharBoss] 仪式兽使用了「野兽咆哮」⇒ 通知轰击储进二阶段                    （真正的唤醒）
[CharBoss] 轰击储：仪式兽进了二阶段 N 个回合仍没等到野兽咆哮 ⇒ 兜底唤醒      （只在真卡死时）
```
