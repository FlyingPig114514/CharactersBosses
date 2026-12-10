# 斗蛐蛐三个 bug：回合号 / 轰击储不出牌 / 仪式兽过早二阶段

> 代码落在 **v0.2.1191 源码之后、版本号待用户改**。三处全部挂在 `ArenaCompat.NoRealPlayers`
> 后面 ⇒ **正常对局一个字节都不变**。编译：`Sts2Target=111` / `113` 都是 **0 error**（全量 Rebuild）。

## 0. 证据来源

| 类型 | 位置 |
|---|---|
| 反编译 | `.refs\sts2_113.dll`（`CombatManager` / `CombatState` / `PlayerCombatState` / `CeremonialBeast` / `PlowPower` / `MonsterModel` / `MonsterMoveStateMachine`）、`mvm.dll`（`MonsterVsMonsterOrchestratorPatch` / `MonsterPersonalBlock_TakeTurnPatch` / `MonsterHpMidpointPatch` / `MonsterMovePlayerScalingPatch`） |
| 实机日志 | `%APPDATA%\SlayTheSpire2\logs\mod_log.txt` 的 20:56:53–20:58:12（两场「储君 vs 仪式兽」，v0.2.1191） |

## 1. `CombatState.RoundNumber` 的真实写入链（①）

```
CombatState.cs:602-608   public int RoundNumber { get; set; }      ← 公共可写自动属性
CombatState.cs:672       RoundNumber = 1;                          ← 构造里初始化
CombatManager.cs:7501    private void SwitchSides(CombatTurnState) ← 全程序集唯一写点
    :7522  if (State.CurrentSide == Player && !extraTurn)
    :7524      State.CurrentSide = Enemy;                          ← 不推进
    :7528  else {
    :7537      if (!extraTurn) State.RoundNumber++;                 ← 唯一的 +1
    :7545      foreach (p in Players) p.PlayerCombatState.IncrementTurnNumber();
           }
```

`PlayerCombatState.cs:49-55` 的 `TurnNumber` 是**独立字段**（初值 1），只在 `IncrementTurnNumber()`
（`:349`）里 +1，而它唯一的调用点就是上面 `:7545`。⇒ **回合号与真人玩家的 TurnNumber 是同生共死的**。

顺带确认 mvm **不写** `RoundNumber`：`mvm.dll` 里 15 处引用全是读（日志、结算参数、
`FirstTurnArrowButtonsPatch.IsFirstTurn() => RoundNumber <= 1` 的投票闸门）⇒ 我们推进它不会和它抢。

## 2. 三个 bug 的根因

### ③「轰击储只打一次轰击就不出牌」—— 我们自己的闸门死锁（**主因，已被日志锁死**）

`CharBossMonster.PrepareTurn` 顶部 v0.2.1171 那道闸门：

```csharp
if (ArenaCompat.NoRealPlayers && LastCompletedTurn > 0 && LastCompletedTurn == TurnNumber) return;
```

而 `TurnNumber` **唯一的 `++` 就在这个 return 后面的方法体里**。⇒ 她跑完第 1 回合之后，
每次 `PrepareTurn` 都被挡回 ⇒ `TurnNumber` 恒为 1 ⇒ 计划永不重算 ⇒ 空回合（`!Awake` 那支）
永远返回空表。日志实证（20:57:46→20:58:08，连续 8 次）：

```
REGENT_BOSS：第 1 回合已经完整行动过（斗兽场给克隆方又派了一次回合推进）⇒ 跳过重算计划
```

那根本不是「同一回合重复派发」，而是**新的一轮被误判成重复派发**。

### ①④「仪式兽第 1 回合的意图被重复执行」+「接近满血进 2 阶段」—— 同一个根因

反编译：`IsInSecondPhase = true` 只在 `CeremonialBeast.SetStunned()`（`:597`）里，
而它唯一的调用者是 `PlowPower.AfterDamageReceived`（`PlowPower.cs:269`）：

```
if (target == Owner && result.UnblockedDamage > 0 && target.CurrentHp <= Amount) { … SetStunned() … }
```

`PlowAmount = 150`（进阶 160），`MinInitialHp == MaxInitialHp == 252`（恐惧 +30 ⇒ 292）。
**单次「拍地」只挂 150 ⇒ 正常要掉到 150 才进二阶段。**

但斗兽场**每回合会把每只怪的 `PerformMove` 多派一次**（本项目早有记录：v0.2.1124 / v0.2.1171 两处注释
+ `ColosseumTurnOrderPatch` 的「同一只怪连着动两次」）。原版怪没人替它挡 ⇒
**「拍地」一回合拍两次 ⇒ 犁 = 150+150 = 300 > 满血 292** ⇒ `CurrentHp <= Amount` 在**满血**就成立
⇒ 之后任何一次掉血立刻 `SetStunned()`。

日志坐实：

```
20:57:19 效果追踪 HP CEREMONIAL_BEAST −3（HP 270/292）
20:57:21 仪式兽使用了「野兽咆哮」（stateId=BEAST_CRY_MOVE）     ← 91% 血进二阶段
```

（要到 `BEAST_CRY_MOVE` 必须先经过 `STUN_MOVE`，而它只由上面那条 `SetStunned()` 写入 ⇒ 267 > 160，
只可能是犁被叠爆。排除了 mvm 的 `MonsterMovePlayerScalingPatch`（只收窄目标）与
`MonsterHpMidpointPatch`（min==max ⇒ 不动 HP）。）

## 3. 落地

| 文件 | 内容 |
|---|---|
| `src/Hooks/Patches/ColosseumRoundAdvancePatch.cs`（新） | ① 竞技场回合推进 watchdog |
| `src/Hooks/Monsters/CharBossMonster.Turn.cs` | ③ 闸门不再死锁（加「回合号也没变」这一条） |
| `src/Hooks/Monsters/CharBossMonster.cs` | 新字段 `PlannedArenaRound`（新战斗清零） |
| `src/Hooks/Powers/BossOrbitalBombardPower.cs` | ③ 兜底唤醒 `ArenaWakeFallbackIfStalled` |
| `src/Hooks/Core/RegentBombardScript.cs` | ③ 在 `Resolve` 的「等无色牌回合」那支调上面那个兜底 |
| `src/Hooks/Patches/ArenaCeremonialBeastPlowPatch.cs`（新） | ④ 把被叠爆的犁压回 `CeremonialBeast.PlowAmount` |
| `src/Hooks/Patches/ArenaCeremonialBeastStunGuardPatch.cs`（新） | ④ 拦掉「HP > 犁」的过早 `SetStunned()` |

### 3.1 为什么「推进回合号」不会和斗兽场抢（重复推进的防线）

1. **Prefix 记下 `RoundNumber`，Postfix 包一层 Task，等敌方回合真正跑完再对账**；
2. 对账只有两种结论：**变了 ⇒ 原版自己推进了 ⇒ 我们一个字节都不碰**（打一行诊断）；
   **没变 ⇒ 照 `SwitchSides` 同一套补**（`RoundNumber + 1` **且**每个玩家 `IncrementTurnNumber()`）。
   ⇒ 结构上**不可能重复 +1**；
3. 「一轮只推进一次」由 `Hook.AfterPlayerTurnStart` 的一个标记保证 —— 斗兽场第 1 回合会把敌方回合
   派**两次**，没有这个标记会一轮跳两级；
4. 只补 `RoundNumber` 是不够的（本模组 `PrepareTurn` 的幂等闸门用的是**真人玩家的 TurnNumber**）
   ⇒ 两笔一起补，和原版 `:7537`+`:7545` 完全同构。

## 4. 风险点

- **多人存档**：`RoundNumber` / `TurnNumber` 都是 `CombatState` 里的普通 int（不是 `RunState` 字段），
  只影响当前战斗的回合序号、回合横幅、`PlatingPower`（`RoundNumber != 1` 的判定）与
  `CombatHistory` 的 `Rd N` 文本。**UDP 存档/断线重连不落盘它们** ⇒ 不改变存档格式。
  ⚠ 但仍属「动战斗状态」：只在竞技场动，且**原版推进过就绝不插手**。
- **mvm 自己的结算**：它的轮转靠 `_clonesFirst` / `_monstersThatHaveActed` / `IsCombatEnding` ping，
  **不读 `RoundNumber`**；它唯一读它的地方是 `IsFirstTurn()`（看台投票只在第 1 回合开放）。
  我们把回合号推进之后，**投票窗口会按原版语义关掉**（第 2 轮起不能改票）—— 这是正确的，
  但用户若反馈「第二轮投不了票」，原因就在这里。
- **④ 的夹层数**：`PlowPower.Amount` 是显示在图标上的数字；夹回 150/160 之后图标数字会变小
  （和原版一致）。若用户希望「斗兽场里就让它叠」，把 `ArenaCeremonialBeastPlowPatch` 停掉即可，
  `ArenaCeremonialBeastStunGuardPatch` 仍会按「HP ≤ 犁」放行。
- **`SetStunned` 前缀跳过时必须填 `__result`**（async 方法）—— 已填 `Task.CompletedTask`，
  否则调用方 `SetStunned().GetAwaiter()` 会 NRE。

## 5. 待实机复验的日志行

```
[CharBoss] 竞技场回合推进：1 → 2            （每轮一行；若看到「原版自己已经推进」则本补丁是空转）
[CharBoss] 准备回合重建：真人第 2 回合 → 她第 2 回合      （不再一直卡在第 1 回合）
[CharBoss] 仪式兽的「犁」被重复叠到 300（原版应为 160）⇒ 已压回 160
[CharBoss] 仪式兽二阶段放行（HP 148/292 已经 ≤ 犁 160）⇒ 与原版同一个时机
[CharBoss] 轰击储：等不到野兽咆哮 ⇒ 兜底唤醒（她的回合=5、打轰击回合=1、已空 4 回合 > 3）
```
