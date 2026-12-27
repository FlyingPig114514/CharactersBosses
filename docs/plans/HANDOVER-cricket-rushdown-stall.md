# 交接：斗蛐蛐里「红蓝观」把对面打晕之后战斗卡死（**已修：v0.2.1702**）

> 写于 2026-12-26 晚，**2026-12-27 定案并修好**。
> **当前已装版本 v0.2.1702**（`install-mod.bat` 已跑、`[verify] 3 份实现的版本串都是 v0.2.1702  OK`），
> 本地已提交 `c02bc54`(1700) / `f0f6446`+`2caf5c8`(1701) / v0.2.1702，**未 push、未打包、未重传工坊**。
> 根因已由 `godot.log` 实证并修掉（见 §四），**只差用户实机复验一次**。

## 一、现象

斗蛐蛐（CricketFight 怪物对战）里，**红蓝观**（`WATCHER_RUSHDOWN`）对上一个原版/Boss 怪
（用户截图里是 Act4Heart 模组的「腐化之心」）打长盘时：

1. 红蓝观的特殊效果「节制」（自己打满 12 张牌 ⇒ 强制结束自己的回合）会反复触发；
2. 恐惧模式下的「时间扭曲」数**对方普通怪物的意图数量**，满 12 就
   「终止所有敌方回合 + 让他们下回合眩晕」；
3. **一旦时间扭曲真的把对面眩晕，战斗就不再推进** —— 用户连续两次复现（截图 + `mod_log.txt`）。

## 二、已经做过的两处修复（都不够，卡死仍在）

| 版本 | 改动 |
|---|---|
| v0.2.1691 | `ArenaTimeWarpIntentsPatch.StunAllEnemies` 的阵营判据从斗兽场专属的 `ArenaCompat.IsCloneMonster`（在斗蛐蛐里双方都 false ⇒ 恒等 ⇒ 对面全被跳过）改成统一判据 `ArenaCompat.SameFaction`。**这处修对之后这条分支才第一次真的生效**，卡死就是从那之后出现的。 |
| v0.2.1700 | `CreatureCmd.Stun(c, "STUN_MOVE")` → `"STUNNED"`（原版判据 `Creature.IsStunned => Monster?.NextMove.Id == "STUNNED"`）。 |
| v0.2.1701 | `StunAllEnemies` 里 `if (ReferenceEquals(c, self)) continue;` —— 以前会 `RequestInterrupt` **她自己**（她正在出手）。 |

## 三、铁证（`%APPDATA%\SlayTheSpire2\logs\mod_log.txt`，14:32~14:34 那一场）

```
[14:33:02] 时间扭曲（数普通怪物意图）：腐化之心 +1 ⇒ 12/12
[14:33:02] 时间扭曲（数普通怪物意图）：满 12 ⇒ 终止**所有敌方**的回合，并让他们下回合眩晕
[14:33:02] 时间扭曲（意图满 12）：眩晕原版怪 1 只、打断角色 Boss 0 只     ← v0.2.1701：不再动自己，眩晕确实落到对面
[14:33:03] 敌方行动入口：PlayPlannedCards（第 11 回合，Plan=4 张）        ← 她的第 11 回合正常开始、正常出牌
…
[14:33:08] 节制：满 12 张 ⇒ 结束她的回合（+2 力量延后到玩家的下回合开始时到账）
…
[14:33:51] ⚠ 战斗 42 秒没有任何推进（不是卡在玩家操作上）：
           side=Player 玩家已点结束回合=True 结束回合按钮=Enabled(visible=False)
           她这一手停在「回合收尾完成(第11回合)」 场上 Boss：[WATCHER_DIVINITY 活 hp=12…
[14:33:57] ⚠ 战斗 48 秒没有任何推进（同上）
[14:34:01] 斗蛐蛐：对局结束 ⇒ 回到正常判定                                        ← 用户按 Esc 退出
```

要点：**卡在「她这一手停在「回合收尾完成(第11回合)」，而 side 仍是 Player」** ——
她的回合收尾步骤走完了，但**换边（hand-off）没发生**，所以谁都不再动。
`⚠ 战斗 N 秒没有任何推进` 是我们的看门狗，**搜这一行就能定位卡死时刻**。

⚠ 注意：同一场里 `节制` 在 14:32:20 / 14:32:45 都触发过**并没有卡**，
**第一次（也是唯一一次）真正打晕对面**（14:33:02）之后才卡 ⇒ 矛头指向「眩晕对面」这一步，
而不是 `节制`。但也别排除两者叠加（`节制` 走 `PlayerCmd.EndTurn(self.Player,…)`，
在斗蛐蛐里这个调用的行为本身没验证过）。

## 四、根因与修法（**已定案 → v0.2.1702**）

### 结论：不是斗蛐蛐的记账，是**我们传错 `CreatureCmd.Stun` 的第二参**，把原版的回合循环打挂了

**铁证在 `%APPDATA%\SlayTheSpire2\logs\godot.log`（那一场冻结时的同一个文件，本次会话查到的）**：

```
[INFO]  [CricketFight] monster CORRUPT_HEART performing move STUNNED
[INFO]  [CricketFight] monster WATCHER_RUSHDOWN_BOSS performing move CHARBOSS_PLAY
[ERROR] Combat #1 turn loop died while its combat is in progress; the combat is stuck
        until the room is restarted: System.InvalidOperationException: no valid state found: STUNNED
   at MonsterMoveStateMachine.FindNextMoveState ← RollMove ← MonsterModel.RollMove_Patch2
   ← Creature.PrepareForNextTurn ← CombatManager.StartTurn ← StartCombatInternal
   ← RunTurnLoopAfter ← … ← CombatManager.ExecuteEnemyTurn → EndEnemyTurn
```

反编译 `Creature.StunInternal(stunMove, nextMoveId)`：

```csharp
MoveState state = new MoveState("STUNNED", stunMove, new StunIntent()) {
    FollowUpStateId = nextMoveId,                       // ★ 第二参 = **晕完之后回到哪一招**
    MustPerformOnceBeforeTransitioning = true };
Monster.SetMoveImmediate(state);                        // NextMove = STUNNED，状态机 ForceCurrentState
```

- 我们写的是 `CreatureCmd.Stun(c, "STUNNED")` ⇒ 那个**临时造**的 `STUNNED` 招式从没 `RegisterStates`
  进 `MonsterMoveStateMachine.States` ⇒ 眩晕那一手走完后，**下一次 `RollMove`**（原版是在**玩家回合开始**
  给所有敌人掷招：`StartTurn → foreach enemy → enemy.PrepareForNextTurn → RollMove`）拿
  `FollowUpStateId = "STUNNED"` 去查 `States` 查不到 ⇒ 抛 `no valid state found: STUNNED`
  ⇒ **整个回合循环那个 Task 死掉**（游戏自己打印 `Combat #1 turn loop died …`）⇒ 全场卡死。
  这正好解释日志里「她这一手停在回合收尾完成(第11回合)」+ `side=Player`：她的回合已经正常收尾、
  换边也发生了，死的是**下一轮玩家回合开始掷招**那一步。
- v0.2.1700 把 `"STUN_MOVE"` 改成 `"STUNNED"` 是**同一个坑**（日志里两条都出现过：
  `no valid state found: STUN_MOVE` 14:19:17 / `no valid state found: STUNNED` 14:24:57、14:33:0x）。
- 原版自己的口径是第二参 **null** ⇒ `StunInternal` 取 `StateLog.Last().Id`（= 被顶掉的那一招，
  也就是「晕完那一回合之后照原样继续出这一招」）。斗蛐蛐自己给怪上眩晕也是这么取的
  （`CricketArena.NextMoveIdAfterCurrentMove`）。
- 斗蛐蛐的记账**不是**问题：眩晕态的怪在 `PerformCricketMoveAsync` 里走的是**正常那条路**
  （`targets = HostileTargetsOf(...)` 非空），`BeginMoveTarget/EndMoveTarget`、
  `BeginSummonCapture/EndSummonCapture`、`CricketMirror.BeginMove/EndMove`、`SetPerforming`、
  `MarkActed` **全都照常闭合**（`godot.log` 里那句 `monster CORRUPT_HEART performing move STUNNED`
  就是它在正常流程里打出来的）。只有 `targets.Count == 0` 那条分支才走
  `ConsumePendingStunAsync`，跟这次卡死无关。

### 改了什么（v0.2.1702）

| 文件 | 改动 |
|---|---|
| `src\Hooks\Patches\ArenaStunNextMove.cs`（新） | 竞技场里给**原版怪**上眩晕的唯一入口：`TryStun(c)` = `CreatureCmd.Stun(c, 合法招式 id)`；id 取 `StateLog.Last().Id`（原版口径），并**要求它在 `States` 里注册过**；拿不到 ⇒ **宁可不眩晕**（打日志），绝不把回合循环打挂。 |
| `src\Hooks\Patches\ArenaTimeWarpIntentsPatch.cs` | `CreatureCmd.Stun(c, "STUNNED")` ⇒ `ArenaStunNextMove.TryStun(c)`；另外 **眩晕态那一手不再计入「意图数」**（`NextMove.Id == MonsterModel.stunnedMoveId` 时前掉，以前被打晕的怪反而给时间扭曲 +1）。 |
| `src\Hooks\Patches\ArenaBorrowedTimeAdaptPatch.cs` | 同一个坑（`"STUNNED"` 当第二参）⇒ 改走 `ArenaStunNextMove.TryStun`。**斗兽场里「预借时间⇒眩晕原版怪」以前也一样会炸**，只是没人撞上。 |

顺带确认（原 §四 的三个问题）：

- **② 节制**：`PlayerCmd.EndTurn(影子玩家)` 这条**早就被我们自己的补丁吞掉了** —— 日志里
  `影子玩家的 PlayerCmd.EndTurn 被吞掉（WATCHER_DIVINITY；她的回合由我们自己的流程收尾）`；
  14:32:20 / 14:32:45 / 14:33:08 三次节制触发后她的计划立刻变 `计划 0 张`、回合正常收尾、
  下一回合照常开始 ⇒ **节制与卡死无关**。
- **③** 「数对面 Boss 出牌」与「数普通怪物意图」两条计数是否该二选一 —— 仍待用户拍板（未改）。
  「腐化之心」（Act4Heart）的出招链它在 `PerformCricketMoveAsync` 里走得很正常，不用再查。

### 还差什么

- **用户实机复验一次**：红蓝观 × 血厚/意图多的怪（腐化之心），打到时间扭曲满 12（约第 11 回合），
  看日志：`时间扭曲（意图满 12）：眩晕原版怪 1 只…` 之后**没有** `⚠ 战斗 N 秒没有任何推进`，
  且 `godot.log` 里没有 `turn loop died` / `no valid state found`。

## 五、怎么复现 / 怎么取证

1. `install-mod.bat`（必须有 `[verify] 3 份实现的版本串都是 vX.Y.ZZZZ  OK`）。
2. 启动游戏，进**斗蛐蛐**的一局：**红蓝观 `WATCHER_RUSHDOWN`（先手/后手都试）× 一个血厚或意图多的怪**
   （用户那局对面是「腐化之心」；用其它原版怪也能凑到 12 点意图）。打到她/对面第 11 回合左右。
3. 日志关键词（`%APPDATA%\SlayTheSpire2\logs\mod_log.txt`）：
   - `时间扭曲（数普通怪物意图）` / `时间扭曲（意图满 12）：眩晕原版怪 N 只、打断角色 Boss M 只`
   - `节制：满 12 张 ⇒ 结束她的回合`
   - `⚠ 战斗 … 秒没有任何推进`（卡死证据，带 `side=` 与「她这一手停在…」）
   - `斗蛐蛐：对局结束 ⇒ 回到正常判定`
4. **卡死的真正铁证在 `godot.log`**（不是 mod_log）：
   - `Combat #N turn loop died while its combat is in progress; the combat is stuck until the room is restarted:`
   - `System.InvalidOperationException: no valid state found: STUNNED`（或 `STUN_MOVE`）
   - 上一行通常是 `[CricketFight] monster <怪> performing move STUNNED`

## 六、环境 / 纪律（新会话必读）

- 仓库：`D:\Sts2ModProject\Downfall Expansion Vanilla Characters as Bosses`，分支 `main`。
- 三目标构建 `-p:Sts2Target=111|113|115`（迭代期可只编 115，**装机前必须跑全量**）。
- 改完必须 `install-mod.bat` 并确认 verify 行；默认**只在本地 commit，不 push、不打包、不上传工坊**。
- 版本串三处同步：`src\CharacterBosses.json`（**含非法 UTF-8 字节，只能字节级替换；别用
  `open(p,'wb').write(open(p,'rb').read()…)` 这种写法 —— 会把文件截空，v0.2.1701 刚踩过**）、
  `src\Hooks\Core\BuildInfo.cs` 的 `Tag`、`workshop\changenote.txt`。
- `workshop\changenote.txt` 从 v0.2.1698 起**一次上传只写一段概括**（≤ 4000 字节，见 `AGENTS.md`）。
- 反编译：`tools\dotnet\dotnet.exe tools\ilspy-cli\bin\Release\net10.0\ilspycli.dll <type|members|search> <dll> <pattern>`；
  游戏 dll `D:\SteamLibrary\steamapps\common\Slay the Spire 2\data_sts2_windows_x86_64\sts2.dll`；
  斗蛐蛐反编译已在 `.tmp\cricket\`（`MonsterMovePatch.cs` 等）；斗蛐蛐 dll 在
  `…\common\Slay the Spire 2\mods\CricketFight\CricketFight.dll`。
- 相关文件：
  - `src\Hooks\Patches\ArenaTimeWarpIntentsPatch.cs`（数意图 + `StunAllEnemies`）
  - `src\Hooks\Powers\BossTemperancePower.cs`（节制 / 时间扭曲计数 / `TriggerAsync`）
  - `src\Hooks\Core\ArenaCompat.cs`（`NoRealPlayers` / `CricketArena` / `SameFaction`）
  - `src\Hooks\Core\CricketDuelCompat.cs`（斗蛐蛐对手、duel side）
- 其它本轮已修好、**别回退**的斗蛐蛐相关改动：`v0.2.1690`（前掉斗蛐蛐对魂缚锁链的扣层/击晕/摘链）、
  `v0.2.1691`（四处 `IsCloneMonster` → `SameFaction`）。
