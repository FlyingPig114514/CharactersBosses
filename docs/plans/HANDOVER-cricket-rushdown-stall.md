# 交接：斗蛐蛐里「红蓝观」把对面打晕之后战斗卡死（未修完）

> 写于 2026-12-26 晚。**当前已装版本 v0.2.1701**（`install-mod.bat` 已跑、`[verify] 3 份实现的版本串都是 v0.2.1701  OK`），
> 本地已提交 `c02bc54`(1700) / `f0f6446`+`2caf5c8`(1701)，**未 push、未打包、未重传工坊**。
> 游戏进程在主菜单（PID 会变），可以随时重开。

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

## 四、下一步该查什么（按优先序）

### ① 眩晕（`CreatureCmd.Stun`）在斗蛐蛐里打断了它自己的「出招记账」

斗蛐蛐的怪物出招走它自己的 `MonsterMovePatch.PerformCricketMoveAsync`
（反编译在 `.tmp\cricket\MonsterMovePatch.cs`），每次出招前后都要
`CricketArena.BeginSummonCapture / EndSummonCapture / EndMoveTarget / EndMove` 这些**成对**的记账，
而且它对「有 `AttackIntent` 的招式」还会调 `QueenBindingPatch.OnAttackAsync`。
如果怪物被 `CreatureCmd.Stun(c, "STUNNED")` 置成眩晕态，它很可能**整招都不走 `PerformMove`**
（原版 `MonsterModel` 就是看 `NextMove` 决定要不要出招）⇒ 斗蛐蛐那对记账没有闭合 ⇒
回合 hand-off 永远等不到 ⇒ 卡死。

**验证办法（最快）**：把 `StunAllEnemies` 里的 `CreatureCmd.Stun` 临时改成
「不眩晕，只 `RequestInterrupt`/什么都不做」，复现一次：
- 卡死消失 ⇒ 就是它，接着做「斗蛐蛐里怎么正确地让对面空过一回合」；
- 照样卡 ⇒ 去看 ②。

**修的方向**（任选，需要先反编译确认）：
- 眩晕之前/之后补一次斗蛐蛐自己的记账（`CricketArena.EndMoveTarget(creature)` 等，反射调用）；
- 或斗蛐蛐里**不用 `CreatureCmd.Stun`**，改成「让对面这一回合的行动作废」的它自己认得的办法
  （例如把它下一招换成一个空过的 move、或只 `RequestInterrupt` 对面的角色 Boss）；
- 参考：我们别处让原版怪眩晕用的是同一个 `CreatureCmd.Stun(x, "STUNNED")`
  （`Patches\ArenaBorrowedTimeAdaptPatch.cs`），那条在斗蛐蛐里**从没被验证过**，同样可能踩同一个坑。

### ② `节制` 的 `PlayerCmd.EndTurn(self.Player, …)` 在斗蛐蛐里的行为

`Powers\BossTemperancePower.cs` 的 `TriggerAsync` 末尾：
`PlayerCmd.EndTurn(player, false, null)`（`player` 是她的**影子玩家**）。
原版这条是给真人玩家回合用的；在斗蛐蛐里影子玩家不是本地玩家，
这个调用是否等价于「结束她的回合、并把 side 交回去」没有验证过。
先加一行日志确认它返回后 `CombatState` 的 `CurrentSide` 是什么。

### ③ 顺带要留意的

- 红蓝观在斗蛐蛐里 `SelfCountDisabledInArenaDread` + `NoteOpponentCardPlayedAsync` 会让
  「数对面 Boss 出牌」与「数普通怪物意图」两条计数**同时存在**，规则上是否该二选一，要问用户。
- 那个「腐化之心」是别的模组（Act4Heart，`mods/` 或工坊 3747537811）的 Boss，
  它自己有没有一套不走 `MonsterModel.NextMove` 的出招链，也值得看一眼。

## 五、怎么复现 / 怎么取证

1. `install-mod.bat`（必须有 `[verify] 3 份实现的版本串都是 vX.Y.ZZZZ  OK`）。
2. 启动游戏，进**斗蛐蛐**的一局：**红蓝观 `WATCHER_RUSHDOWN`（先手/后手都试）× 一个血厚或意图多的怪**
   （用户那局对面是「腐化之心」；用其它原版怪也能凑到 12 点意图）。打到她/对面第 11 回合左右。
3. 日志关键词（`%APPDATA%\SlayTheSpire2\logs\mod_log.txt`）：
   - `时间扭曲（数普通怪物意图）` / `时间扭曲（意图满 12）：眩晕原版怪 N 只、打断角色 Boss M 只`
   - `节制：满 12 张 ⇒ 结束她的回合`
   - `⚠ 战斗 … 秒没有任何推进`（卡死证据，带 `side=` 与「她这一手停在…」）
   - `斗蛐蛐：对局结束 ⇒ 回到正常判定`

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
