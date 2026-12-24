# 多人：锁定提前定 + 顶栏 Boss 悬停提示 + 背景/BGM 跟锁定者（v0.2.1615）

> 用户 2026-12-24 的反馈（原文要点）：
> 「有玩家反馈多人时在 boss 战前不能知道所有 boss 具体是谁，不好做针对，容易被信息差
> （原版因为多人时也只有一个 boss，并且这个 boss 在这一幕开始的时候就公布了，所以不会有信息差的问题），
> 并且也不知道会被谁锁定（还是信息差）」
> ⇒ 四条要求：
> 1. **Boss ↔ 玩家的锁定关系在「这一幕开始」时就决定**；
> 2. 顶栏 Boss 头像的**悬停提示**改成显示「全部 Boss + 谁会盯上你」；
> 3. 恐惧模式 **1、2 层**：支配和 Boss 遭遇**分成两个框**（和三层一样，都用原版框）；
> 4. 多人时 Boss 战的**背景与 BGM** 取决于「该玩家进入时锁定的那只 Boss」，之后换锁定**不再改**。

## 0. 现状（改之前）

| 项 | 现在怎么定 | 位置 |
|---|---|---|
| 本场阵容（主 + 副） | 本幕地图生成时就定好：`BossLineups.For(act, fight)`（`[0]`=主，`[1..]`=副；房主算、广播、客人照抄） | `Core/BossLineups.cs` |
| 锁定关系 | **进战斗后**才算：`BossLockOn.AssignmentOf(combat)` → `ComputeAssignment`（纯函数；按「玩家花名册（NetId 升序）」× 「Boss 花名册（怪物 id 升序）」取模对齐） | `Core/BossLockOn.cs` |
| 顶栏 Boss 悬停 | 原版 `NTopBarBossIcon.RefreshBossIcon()` 里拼 `_hoverTips`：非恐惧单 Boss = `static_hover_tips.BOSS`（`{BossName}` / 「在这个阶段的终点，你将和[gold]{BossName}[/gold]战斗。」）；双 Boss = `DOUBLE_BOSS`；**恐惧 + 有支配时只加 `ascension.DREAD` 那一条（Boss 遭遇那条被跳过）** | 原版 |
| 背景 | 按**主 Boss** 的角色（v0.2.1614） | `Patches/BossRoomBackgroundPatch.cs` |
| BGM | 按**本场遭遇**（= 主 Boss 的遭遇） | `BossHookBridge.SideTurn.cs:1561` → `BossBgm.OnCombatStart` |

## 1. 锁定提前定（`BossLockOn.LockersOfMe`）

**关键观察**：多人的锁定本来就是**纯函数**，只要把它依赖的两个花名册换成「战前也能拿到的东西」，结果和战斗里算的**完全一样**：

- 玩家花名册 = `RunState.Players` 按 `NetId` 升序（和战斗里 `RealPlayers` 的顺序同一套）；
- Boss 花名册 = 本场 `BossLineups.For(act, fight)` 里每个 Key 的**怪物 id**，去重后按 `Ordinal` 升序
  （和战斗里 `OurBossesSorted` / `BossRank` 用 `SafeEntry` 排序同一套）；
- 锚点 = `玩家花名册[rank % 人数]`。

⇒ 新增 `BossLockOn.LockersOfMe(act, fight)`：幕一开始就能算出「本机玩家会被阵容里哪几只 Boss 锁定」，
并在第一次算的时候**缓存**（键含本局种子 + 幕 + 场 + 本机 NetId），之后背景 / BGM 都读这一份 ⇒ 天然「不再改」。

⚠ 进战斗后的 `ComputeAssignment` **一个字都不改**（战斗内行为零变化）；两者在正常情况下必然一致。

## 2. 顶栏悬停（`Patches/TopBarBossHoverTipPatch.cs`）

挂 `NTopBarBossIcon.RefreshBossIcon` 后缀（和 `TopBarBossIconFallbackPatch` 同一个方法，互不干扰：那条只管贴图）。
只在「本幕的 Boss 遭遇里至少有一场是我们的」时接管，否则原样返回。接管后**重建** `_hoverTips`：

```
① Boss 框
   双 Boss（Act.SecondBossEncounter != null 且不是「只看第二只」）：
       title = static_hover_tips.DOUBLE_BOSS.title（原版：{主1} & {主2}）
       desc  = 我们的 DOUBLE_BOSS_MULTI（列出两场各自的全部 Boss + 各场的锁定者）
   单 Boss：
       title = static_hover_tips.BOSS.title（原版：{BossName}）
       desc  = 阵容 ≥ 2 只（多人）⇒ 我们的 BOSS_MULTI（列出全部 Boss + 锁定你的那只）
              阵容 = 1 只（单人）⇒ 原版 BOSS.description（不加「将会盯上你」）
② 支配框（仅恐惧模式且 RunState.Dominion != null）：原版那条 `ascension.DREAD` + `dominion.ExtraHoverTips`
```

- 多人版文案（新表 `static_hover_tips` 里我们自己的键，16 语言）：
  - `CHAR_BOSS_MULTI.description` = `在这个阶段的终点，你将和{BossList}战斗。{Lockers}将会盯上你。`
  - `CHAR_BOSS_MULTI.double_description` = `在这个阶段的终点，你将和{GroupList1}与{GroupList2}战斗。{Lockers}将会盯上你。`
  - `CHAR_BOSS_MULTI.listsep` = `、`（列表分隔）、`CHAR_BOSS_MULTI.and` = `与`（双 Boss 连接词）
- 名单里的每个名字 = 该 Boss 遭遇的 `Title`（和原版 `{BossName}` 完全同一份文字，**带 `[gold]`**）。
- **恐惧 1、2 层**：原版在「恐惧 + 有支配」时把 Boss 那条跳过了 ⇒ 现在我们**照三层的样子**两条都给
  （Boss 框在前、支配框在后，和三层原版顺序一致）。

## 3. 背景 / BGM 跟锁定者（多人）

- 背景：`BossRoomBackgroundPatch.Apply` 里，**多人局**（≥2 名真人玩家）改用
  `BossLockOn.LockersOfMe(act, fight)` 的第一只 Key 取前缀（单人仍是主 Boss，行为不变）。
- BGM：`BossHookBridge.SideTurn.cs` 调 `BossBgm.OnCombatStart(...)` 时，多人局把「本场遭遇」换成
  **锁定本机玩家那只 Boss 的遭遇**（`LockersOfMe` → `BossKeys.EncounterOf(key).Id.Entry`）；单人不变。
- 两者都读第 1 节那份**缓存**⇒ 之后锁定关系变化（有人阵亡、Boss 阵亡）时背景与 BGM 都不再改。
- 纯本地表现（背景是本地画的节点、BGM 是本地播放），不写任何同步状态 ⇒ 不影响联机。

## 4. 不动的东西 / 风险

- 战斗内锁定计算（`ComputeAssignment` / `PureVictim` / `Rebalance`）**完全不动**；
- 顶栏图标贴图（`TopBarBossIconFallbackPatch`）不动；只在它旁边加一条管 `_hoverTips` 的；
- **单人局一律不动**（用户 2026-12-24：「单人不用改」）：悬停提示那一支在 `lineup0/lineup1 长度都 < 2`
  时**直接 return**（连恐惧模式那两框也不改，保持原版「支配盖住 Boss 遭遇」的样子）；背景与 BGM 同样只在
  `lineup ≥ 2` 时才按锁定者取。
  实机（单人）日志：`顶栏 Boss 悬停提示：单人（阵容 1 只）⇒ 保持原版提示不动`，且没有 `锁定预告` 那行。
- 未实机验证的部分：多人局（没有第二台机器）。多人时看这几行：
  `锁定预告（幕开始算好、之后冻结）：… ⇒ 会锁定我的是 [...]`、
  `顶栏 Boss 悬停提示：第 N 幕 · 单/双 Boss · fight=0 · 阵容0=[…] 阵容1=[…] · 框 K 个 · 多语文案=有`、
  `Vantom 背景：多人 ⇒ 按「锁定本机的 Boss」取`。


## 5. v0.2.1617：7 人联机（观者 + 蕾忍 各 +1）

- `BossLineups.MaxPlayersPerFight` = **5 + 观者可用 + 蕾忍可用**（`WatcherBonus()` / `NinjaBonus()`）。
  两者都是布尔 ⇒ 装两份观者 mod 也只 +1；蕾忍那条要求 `NinjaTypes.T("LexNinja2")` 解析得到（拿不到角色类型时
  立绘会退化成占位愚者，所以不算「可用」）。
- 站位（`BossEnemySpreadPatch`）：7 只 = 六人那张「平行四边形 3 行 2 列」原样 + **第一行最右**再加一格
  （`X = 右缘`：1920 + 默认 SpreadX=200 时正是 1770；`Y = 上排 = baseY − 133`）。索引 5 与 6 共用同一个 X，
  靠 Y 上下分开；名字叫「行1最右」。
- 6 只 / 7 只共用的其它放宽不用改：`SixBossFight()` 判 `PlayersPerFight() >= 6`、Boss 节点 `Scale = 0.8`、
  上下幅度 `±0.95×SpreadY`。
