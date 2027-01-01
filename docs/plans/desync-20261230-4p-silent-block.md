# 2026-12-30 21:57 四人联机不同步——「静默猎的格挡差 4 点」

> 用户报：`characterbosses_report_20261230_215721.zip`（房主）/ `…215723.zip`（客人A）/
> `…215802.zip`（客人B，**另一局**：11-28 那次的普通战斗，`场上我方 Boss=0`，与本条无关）
> + `godot (6).log`（房主，0.115）/ `godot (7).log`（客人A，0.113）。
> 本文件的结论全部来自这两份包里的日志，没有一条是推测。

## 1. 结论（一句话）

**唯一分叉点**：第 4 轮敌方回合结束时，玩家「静默猎」（`P#aea3c5`）的**格挡**在房主端是 **13**、
在客人端是 **17**；其余所有生物的血量/格挡/能力、RNG 计数器、牌堆两端**逐字相同**。
这 4 点格挡的差额来自那串 5 点群攻里**房主端多吃了一笔 4 点**（见 §3），
而房主端**没有任何 `HP …` 记录**对应它 ⇒ 它不是掉血，而是有人直接扣了格挡
（`Creature.LoseBlockInternal`）—— 我们原来的逐笔追踪看不见这条路（§4 已补探针）。

## 2. 证据：原版状态转储只差一行

`godot (6).log`（房主）收到 `State divergence message received for player 76561199074363039 checksum ID 643!`
（上下文 `After enemy turn end. Local: 632597. Remote: 3505165072.`），后面跟着 **LOCAL / REMOTE STATE DUMP**。
把两份转储的生物段逐行 diff，**只有一行不同**：

```
  L Current HP: 40 Max HP: 76 Block: 13 Power count: 4      ← 房主
  R Current HP: 40 Max HP: 76 Block: 17 Power count: 4      ← 客人
```

客人端的 `godot (7).log` 里是同一条消息的反向版本（Local 17 / Remote 13）。
⇒ 分歧**就是这一个数字**，不是血量、不是能力、不是牌堆、不是 RNG。

我们的 `characterbosses_desync.txt` 里 `随机数流计数` 两端也一致：
`CombatTargets=17 Shuffle=85 CombatCardSelection=5 CombatCardGeneration=5 MonsterAi=2 CombatEnergyCosts=0`。

## 3. 分歧发生在哪一笔

两端 `效果追踪` 的「真实改动」事件流（去掉预演、去掉时间戳）**完全一致，各 151 条**，
只在最后 3 条上出现唯一差异：

```
房主：21:57:00 HP  Silent −0（格挡 9  HP 40/76）→ BLK Silent +4（原格挡 9）
客人：21:57:01 HP  Silent −0（格挡 13 HP 40/76）→ BLK Silent +4（原格挡 13）
```

那一笔的现场（两端同）：

1. `静默猎`（`SILENT_BOSS`，`SPEEDSTER_POWER:3` = 速行者）打出 `PREPARED`（抽 2 张）；
   每次抽牌 `SpeedsterPower.AfterCardDrawn` 对 `HittableEnemies` 全体造成 3 点 Unpowered 伤害；
2. 前两批（每名玩家各 3 点）两端一致：Silent 24 → 21 → 18；
3. 第三笔是她的**多目标攻击**（`props=Move`，我们那条 `群攻豁免：… 恢复成 4 名真人玩家` 两端都打了），
   **伤害 5 点**——GuardianCharacter 8→3、Collector 3→0 且掉 2 血、Hermit 3→0 且掉 2 血、
   **客人端 Silent 18→13（正好 5）**；
4. **房主端 Silent 18→9（等于吃了 9 点）**，多出的 4 点没有任何 `HP` 行对应。

同一时刻 `静默猎` 被**荆棘**反伤打死（`SILENT_BOSS −6`、`−3`，HP 9→3→0），
房主端日志出现 `PLAY PREPARED 不等它的收尾（她已死亡）→ 继续下一张`，
剩下的两笔伤害在 `done PREPARED` / `出牌阶段结束` **之后**才落地（中间还夹了 3 条
`钩子广播兜底：战斗状态为 null`）；客人端那两笔则落在「不等收尾」**之前**。
⇒ 两端对「她死后剩下的伤害什么时候结」判断不一致，这是可疑的触发条件（尚未定论）。

## 4. 这一版做了什么（v0.2.1762，只加日志）

新增只读探针 `LoseBlockTracePatch`（`Patches/DesyncEffectTracePatch.cs`）：
挂 `Creature.LoseBlockInternal(decimal)` 前缀，打一行

```
效果追踪 BLK− <谁> −N（原格挡 M）← <调用栈线索>
```

只在本场有我们 Boss 的战斗里记、只写日志、不动任何战斗状态（与 `HP` / `BLK` 两条同一套预算与格式）。
下次复现时，那笔「凭空少的 4 点格挡」会直接带上**是谁扣的、从哪一行代码扣的**。

## 5. 待办 / 下一步

（2026-12-30 22:39 三人局又不同步 —— 见 §6，那条已经定位并修掉。）

1. 用户再打一局联机（同一套 4 人配置），出不同步后各端再导出一次报告包；
2. 在 `characterbosses_recent.txt` 里搜 `BLK−`：房主端 Silent 那笔 4 点会带着调用栈线索；
3. 若线索指向我们自己的某个补丁（最可疑的是「Boss 死在出牌中途」那条
   `不等它的收尾（她已死亡）` 逃逸路径 —— 两端对「剩下的伤害什么时候结」判断不同），
   就把那条路径改成「不死等、但保证残余伤害在同一处结完」；
4. 相关但独立：`SILENT_BOSS` 被荆棘反伤打死时那 3 条 `钩子广播兜底：战斗状态为 null`（两端各 3 条、
   调用栈都是 `NEnergyCounter.RefreshLabel → Hook.ModifyMaxEnergy`，属界面刷新）已知无害。

## 6. v0.2.1763：22:39 三人局（三层 Boss「亡灵」）—— Boss 自己的奥斯提少了「无瑕」

用户报：「又发生了不同步，不过是 3 层 boss」，给了 `22:39:45` / `22:40:34` 两个报告包
与 `godot (9)(10)(11).log`（另附的 `215802 (1).zip` 与 11-28 那份是同一个文件，与本次无关）。

原版 `StateDivergenceMessage`（checksum ID 789，上下文
`finished action execution GenericHookGameAction id 84 owner 76561199832429423`）
的 LOCAL / REMOTE 状态转储，**生物段只有两处不同**：

```
房主(本地)：MONSTER.OSTY 7/7 → [MINION_POWER]              （2 个 power）
客人(远端)：MONSTER.OSTY 7/7 → [MINION_POWER, PET_DEBUFF_IMMUNITY_POWER]   （3 个 power）
房主(本地)：MONSTER.OSTY 6/6 → [MINION_POWER]
客人(远端)：MONSTER.OSTY 6/6 → [MINION_POWER, PET_DEBUFF_IMMUNITY_POWER]
```

即**「无瑕」（`PET_DEBUFF_IMMUNITY_POWER`）在房主端少发了两只**（客人端 4 只奥斯提全有，
房主端只有 2 只有）。血量、格挡、其余能力、RNG 两端全同。

成因：「无瑕」只在两处发 ——
1. 战斗开始：`BossHookBridge.FireCombatStart` → `PetsDebuffGuard.GrantAsync`（**await 着**发，两端一致）；
2. 玩家回合开始：`PetsDebuffStripPatch` → 同一个 `GrantAsync`（**fire-and-forget**，补发中途召唤的）。

而**奥斯提是在她的回合里被召出来的**（亡灵契约师的缚魂命匣 / 剧本召唤）⇒ 赶不上第 1 处，
只能等第 2 处那次**不等它完成**的补发 ⇒ 一端在状态校验之前发完、另一端没赶上 ⇒ 分叉。

修法：**「无瑕」和爪牙标记一起发**。`BossOsty.MarkMinion` 是每个召唤点（首次召唤、
缚魂命匣复活、`BossShadowPets` 收编）都必经的一处，原本只发 `MinionPower`；
现在同一笔里 `await` 着先发 `MinionPower`、再发 `PetDebuffImmunityPower`（已有就跳过）⇒
两端必然同时到账。第 2 处补发保留当兜底。

## 7. v0.2.1764：23:47 那局（三层「养手骨」）—— Boss HP 差 9 点，但两端日志逐条相同

用户报：「新的一局在 3 层发生了不同步（我是客机）」，给了 `23:47:38` / `23:47:48` 两个报告包
与 `godot (12)(13)(14).log`（`215802 (2).zip` 仍是 11-28 那份旧文件，无关）。

**原版状态转储（checksum ID 2263，上下文
`finished action execution PlayCardAction card: CARD.SHIV (4775821) index: 214`）唯一差异：**

```
L Current HP: 520 Max HP: 546 Block: 0 Power count: 4     ← 房主（＝ f2）
R Current HP: 511 Max HP: 546 Block: 0 Power count: 4     ← 客人（＝ f1）
MONSTER.NECROBINDER_BOSS（养手骨，带 BOSS_OSTY_UNDYING_POWER）
```

**这次两端的 `效果追踪` 逐条相同**（各 1727 条真实改动，连下面这一串都一模一样）：

```
HP SILENT_BOSS −9（146/550）
不死：奥斯提只剩 1 点生命 ⇒ 这一击改由亡灵契约师本人承受   ×2
HP NECROBINDER_BOSS −9（格挡 0 HP 529/546）      ← 529 → 520
HP REGENT_BOSS −9（442/555）
HP IRONCLAD_BOSS −0（格挡 39）
```

⇒ **多出来的那 9 点根本没走 `Creature.LoseHpInternal`**：要么一端「回血」了 9，要么有人直接写了血量
（`Creature.HealInternal` / `SetCurrentHpInternal` 这两条入口我们的追踪一直没挂）。

**顺带发现（重要）**：这两端跑的**游戏版本不同** ——
房主 `0.115 主线`（`CharacterBosses.Impl115`）、客人 `0.113 beta`（`CharacterBosses.Impl113`）。
我们的补丁按目标版本编译，`#if STS2_115` 分支两端**行为不同**：例如
`BossOstyUndyingPower.CapToLeaveOne` 的「预览 vs 真伤害」闸门只在 0.115 有
`DamagePreviewTiming`，0.113 那边退回启发式 `RealDamageGate.Inside` ⇒
「一边把预览当成真伤害、多补一笔」是有现成温床的。**建议联机双方用同一个游戏版本。**

**这一版（v0.2.1764）补的探针**（只读、只写日志，与 `HP`/`BLK` 同一套预算与格式）：

* `HealTracePatch` → `Creature.HealInternal(decimal)` ⇒ `效果追踪 HP+ <谁> +N（原 HP x/max）← 调用栈`
* `SetHpTracePatch` → `Creature.SetCurrentHpInternal(decimal)` ⇒ `效果追踪 HP= <谁> → N（原 HP x/max）← 调用栈`

⇒ 下次复现，那 9 点无论是「host 回了 9 血」还是「guest 被直接改了血」，都会带着调用栈出现在日志里。

### 更正（v0.2.1765）：两端**不是**不同游戏版本

§7 里写的「房主 0.115 / 客人 0.113」是**误判**：那行取自客人 `characterbosses_trace.txt` 里
**很早以前一次会话**（13:59）的旧记录（trace 是**跨会话追加**的，一份文件里 77 个 `===== 新进程 =====`）。
按每份 trace 的**最后一次会话**核对：两端**都是 `0.115 主线`、都跑 `v0.2.1763`**：

```
f1(客人) 最后一次会话 22:48:25 → Impl115 / 游戏版本 0.1.0+5b7e59a…，探测=0.115 主线
f2(房主) 最后一次会话 22:46:46 → Impl115 / 游戏版本 0.1.0+5b7e59a…，探测=0.115 主线
```

⇒ 版本差异这条线索**作废**，「同版本、同模组、同 1727 条追踪」的前提下仍差 9 点血量，
更能说明那 9 点走的是我们**没挂探针**的那两条路（`HealInternal` / `SetCurrentHpInternal`，v0.2.1764 已补）。
读取日志时的教训：**trace / desync 文件是跨会话追加的，取「最后一次会话」而不是第一条匹配**。

## 8. v0.2.1766：客机看到原版「永世沙漏」而不是 4 只角色 Boss

用户报：「一进房间就有一个客机不同步了，他说他那里看到的 boss 是永世沙漏而不是 4 个角色 boss」。

`godot (16).log`（那台客机，`E:\...` 盘）`StateDivergenceMessage`（checksum 0，`After player turn start`）
的 LOCAL/REMOTE 状态转储：**本地（那台客机）= 只有 `MONSTER.AEONGLASS` 2782 血**，
远端（其他人）= 4 只角色 Boss + 奥斯提；顺带那台客机身上玩家也没有 `LOCK_ON_POWER`（因为场上没有我们的 Boss）。
两端模组版本都 `v0.2.1765`、游戏都 `0.115`（从 `godot (16).log` 的 mod 清单核对：`CharacterBosses (0.2.1765)`）。

**根因**（同一局另一台客人的日志里直接看得到）：

```
[00:03:02] 客人端：第 3 幕第二场Boss 同步槽位还是原版（ENCOUNTER.AEONGLASS_BOSS）⇒ 房主数据没到 / 房主没换…
[00:03:02] 客人端：还没收到房主的玩法设置 ⇒ 共用匹配池先按「开」算
[00:03:02] Boss 替换判定：… 第 3 幕第二场 … 结果=**不替换（保持原版）** …
[00:03:03] 客人端：第 3 幕第二场按**房主的结论**替换 ⇒ REGENT_CHOICE_BOSS_ENCOUNTER   ← 这一秒数据才到
```

`BossConfig.SharePoolForGameplay` 的客人端兜底以前**先按「开」算**，理由写的是
「房主真的关着时同步槽位会是我们的遭遇，客人早就跟随了，走不到这一步」——
**这个前提恰恰在「房主数据还没到」时失效**：走到这一步就说明同步槽位还是原版，
而「共用匹配池 = 开」会在那一场**按种子抽一次「要不要保留原版 Boss」**
⇒ 一半概率把第 3 幕第二场的原版 `AEONGLASS`（永世沙漏）留下来，房主那边是「关」⇒ 客人打原版、房主打 4 只角色 Boss。
数据晚到一秒（上面那位客人）就自己纠正成 REGENT_CHOICE；晚到进房之后（报这 bug 的那台）就是永世沙漏。

**修法**：默认值改成「关」——客人端**没收到房主玩法设置时一律替换成角色 Boss，不抽签保留原版**。
房主真的开了「共用匹配池」时数据是到的（`HostSharePool.HasValue`），不受影响。

顺带核对：`NeverReplaceForGameplay` / `Asc10Act3OneEachForGameplay` 的客人端兜底本来就返回 false，
`IsMapEnabledForGameplay` 的客人端兜底走「原版地图默认开」⇒ 都不产生「保留原版 Boss」的抽签，只有这一处有。

## 9. v0.2.1767：黑球机（故障机器人 · 群起攻之）联机不同步 —— 双尾鼠少「无瑕 / 宠物球护盾」

玩家反馈（2026-12-30 23:56）：「黑球机导致联机不同步」（没有主机日志，只给了
`godot (18).log` + `mod_log (4).txt` + 他的报告包）。**客人端**自己的 `godot (18).log` 里就有
原版 `StateDivergenceMessage`（checksum 322，`After player turn start`）的 LOCAL / REMOTE 状态转储，
两端生物段只差一处：

```
双尾鼠 MONSTER.TWO_TAILED_RAT 22/22
  本地(客人)： 3 个 power = [为你而死, PET_DEBUFF_IMMUNITY_POWER, PET_ORB_GUARD_POWER]
  远端(主机)： 1 个 power = [为你而死]        ← 另外两只鼠两端都只有 1 个
```

即「无瑕」与「宠物球护盾」这两个 power **一端有、一端没有**。
成因和 v0.2.1763（亡灵 Boss 的奥斯提少「无瑕」）**完全同一类**：这两个 power 以前只由
「战斗开始（`BossHookBridge.FireCombatStart` → `PetsDebuffGuard.GrantAsync` / `PetOrbGuard.GrantAsync`，await 着发）」
与「玩家回合开始（`PetsDebuffStripPatch`，**fire-and-forget 补发**）」两处扫场发放；
而黑球机的双尾鼠里有一批是**她的回合里**才补召的（「群起攻之」/「呼唤同伴」）⇒ 赶不上第一处，
只能等下一次补发，而不等它完成 ⇒ 一端在校验前到账、另一端没赶上。

修法：`BossRats.AddRatAsync` 里**和「为你而死」同一笔 await 着发**这两个 power（已有就跳过）；
「呼唤同伴」里以**敌方**身份加入的新同伴（`BossRats.cs` 那条 `CreatureCmd.Add<TwoTailedRat>`）
也当场发一遍。扫场补发那两处保留当兜底。

## 10. v0.2.1768：刀扇 + 王之凝视时打小刀极卡（帧率个位数）

用户：「是在我有刀扇和王之凝视的时候打小刀然后不同步的，上次好像也差不多」+
「有刀扇和王之凝视的时候打小刀会非常非常卡，只有几帧」。

机制（两者是同一件事的两面）：

* **刀扇**（`FanOfKnivesPower`）让小刀**打全体** ⇒ 一发小刀同时命中 4 只 Boss（多段时更多）；
* **王之凝视**（`MonarchsGazePower`）每受一次伤害就给目标挂一层
  `MonarchsGazeStrengthDownPower`（临时减力量）⇒ **每一段伤害都改一次力量**；
* 我们这边 `BossFrameTickPatch.RefreshPanelIfStatsChanged` 每帧比「力量/集中/球」指纹，
  一变就 `RefreshPlannedIntents()`（完整重算 + 发布原版意图）+ `BossHandUi.RefreshForce()`（重画整块面板）
  ⇒ 一次小刀能让**每只 Boss 每帧各刷一遍**；实测代价见用户日志
  `慢帧拆解 109.4ms = … 指纹-抽牌108.5`、`性能(5s): fps 现=59 最低=1`。

这一版做的（`src/Hooks/Patches/BossFrameTickPatch.cs`）：

1. `RefreshPanelIfStatsChanged`：每只 Boss 一个 **150 ms 冷却**（`PanelRefreshReady`）。
   冷却没到时**不动 `LastStatsPrint`** ⇒ 下一帧还会再来，数字最终对得上；
2. `RefreshIntentsIfDrawsChanged`（那条 108 ms 的）：每只 Boss **200 ms 冷却**（`DrawRefreshReady`），
   冷却没到就**保留 `IntentsDirty`**、下一帧再算。

⇒ 意图/面板数字最多晚 0.2 秒，换来「一发小刀不再把 4 只 Boss 的整块重算挤在同一帧」。
（这两处都是**纯显示**重算；它们原本被放在帧回调里每帧跑，属于之前记录的「帧回调里改状态」风险面，
节流后每帧做的事更少，对上一次 23:47 那类「只在一端多算了一笔」也只会更安全。）


## 11. 玩家反馈批量排查（2026-12-31 夜，玩家 `bug反馈压缩.zip` + `CharacterBosses_logs_20261230-31.zip`）

两位玩家（群主「飞猪」= 房主；W1LD1CECA7 = 客人）交上来的包里有 **6 份 RitsuLib `state-divergence-report.txt`**
与两个版本的 mod_log：**0.2.1734**（12-30）与 **0.2.1768**（12-31）。玩家的抱怨 4 条：
①养手骨直接不同步 ②抉择储导致队友手里有自己的牌 ③华丽猎 / 根除骨结算异常 ④不同步崩了之后重开，被动弃牌摸牌不生效（第 2 回合起）。

### 11.1 养手骨 = 三份报告，一个根因（已修，v0.2.1787）

| 报告 | 版本 | 阵容 | 差异 |
|---|---|---|---|
| 12-30 22:14（房主，4 人局） | 0.2.1734 | 亡灵/故障/储君/铁甲 | `creatures[9].powers`：房主多一条 `PET_DEBUFF_IMMUNITY`（**无瑕**）⇒ v0.2.1763 已修 |
| 12-31 19:32（客人） | 0.2.1768 | `NECROBINDER_OSTY` + `DEFECT_EVENT` | `creatures[3].currentHp` 房主 500 / 客人 504；combatHistory #156 房主多一条 `SILENT dealt 4 damage to NECROBINDER_BOSS` |
| 12-31 20:23（客人） | 0.2.1768 | `NECROBINDER_OSTY` + `IRONCLAD_VULN` | `creatures[2].currentHp` 房主 469 / 客人 474；#147 房主多一条 `REGENT dealt 5 damage to NECROBINDER_BOSS` |

两份 0.2.1768 的日志对齐后（房主钟 ~4 秒快）**逐行同构，只差一条**：

```
房主 19:32:37  效果追踪 HP  OSTY −4（HP 5/12）
               效果追踪 HP  NECROBINDER_BOSS −0（HP 504/546）
               效果追踪 HP  NECROBINDER_BOSS −4（HP 504/546）     ← 只有房主有
               不死：…奥斯提吃 0、溢出 4 点改由亡灵契约师承担
客人 19:32:33  效果追踪 HP  OSTY −4（HP 5/12）
               效果追踪 HP  NECROBINDER_BOSS −0（HP 504/546）

房主 20:23:08  效果追踪 HP  NECROBINDER_BOSS −1（475/546）
               效果追踪 HP  NECROBINDER_BOSS −5（474/546）        ← 只有房主有
               不死：…奥斯提吃 7、溢出 5.0 点改由亡灵契约师承担
客人 20:23:04  效果追踪 HP  NECROBINDER_BOSS −1（475/546）
```

⇒ **根因：`BossOstyUndyingPower` 的「不死溢出」只在房主那一端补了伤害。**
两处不对称，都在 v0.2.1787 修掉：

1. `CapToLeaveOne` 里「是不是真伤害」的第二道判据是 `RealDamageGate.Inside`
   （`CreatureCmd.Damage` 的**本地**前缀深度计数）—— 联机两端入栈路径不同 ⇒ 房主 `depth > 0` 补了、
   客人 `depth == 0` 没补。0.115 上官方已经把 `DamagePreviewTiming` 当显式入参传进来
   （`CreatureCmd.Damage` → `GetDamageResults(..., None)`，预览走 `Immediate` / `Poison`）
   ⇒ **只认这一个判据**，那段启发式只在 0.113 及以下保留。
2. **`allowed == 0`（奥斯提只剩 1 血）时不再从钩子补溢出**：那一击本来就由
   `RedirectWhenOneHpPatch`（`DieForYouPower.ModifyUnblockedDamageTarget` 后置，把目标改回亡灵契约师本人）
   承担 —— 它只是「改算出来的数字」，两端必然一致。以前这里又补一次 `CreatureCmd.Damage`
   ⇒ 同一击 Osty 吃 4、亡灵契约师再吃 4（19:32 那份报告）。

### 11.2 其余三条（证据不足，等新版本日志）

- **抉择储「队友手里有自己的牌」**：这四份 mod_log 里一条 `指导：…` 都没有（那几局没遇到抉择储，
  或者日志已经轮转），没有可对齐的证据。代码层面已经按知识恶魔那套「锁定的玩家选、其它端等」
  写好了（`ChoiceRegentPickPatch`），**但 `ChoiceRegent.Picks` 是本机记账** ——
  如果被锁定的玩家在**另一台机器**上选，另一端 `EntryAllowed` 会拿到「没挑过」⇒
  第 1 回合那张「只有选了星位序列才打出的天际钻头」会在两端打出不同的结果。这一条下次复现要抓日志。
- **华丽猎 / 根除骨「结算异常」**：日志里没找到对应的异常行（`失败 / 异常 / Exception` 只有别的模组的启动期报错）。
- **「不同步崩了重开之后被动弃牌摸牌不生效（第 2 回合起）」**：同样没有日志证据；怀疑是重开读档后
  `CharBossMonster` 的逐回合记账字段（`ScriptEnergySpent` / `BlocksVanillaDraw` 一类）没恢复。


## 12. 手机端卡成 PPT（玩家「哲哲」，2026-12-31 → v0.2.1788 探针 / v0.2.1791 修复）

玩家原话：「卡成PPT了」「关了背景之后依旧卡成PPT」「而且退出战斗后依旧保持PPT」。
日志（`sts2-logs-7305903510271952282.zip`，v0.2.1790，一层「故障 1 号」+ 3 只双尾鼠）：
```
慢帧拆解 372.1ms = 前置10.9 指纹4.7 慢车道343.1 手牌栏0.4 … | 慢-随机预测1.1 慢-顾问词表0.8 慢-顾问宠物0.7 慢-随从摆位339.8
帧回调耗时(每120帧): avg=122.778ms max=1688.074ms
```
1. **v0.2.1788**：慢帧拆解行加了「慢车道子段」（`SlowStart/SlowStep`，≥0.5ms 才打名字）⇒ 一次就定位到 `慢-随从摆位 ≈345ms`。
2. **v0.2.1791（真因）**：`随从摆位` 是**错怪**。
   - `#if STS2_111` 那一整块（`WatcherRuntimePatches.TryInstall` / `WatcherDivinityVfx.StopIfDead` /
     `DownfallCollectibleCompat.TryInstall` / `WatcherOmegaMechanics.TryInstall` / `CricketDuelCompat.TryInstall` /
     `CricketSoulboundKeepChainsPatch.InstallIfNeeded` / `CollectibleCopyMarker.LogNetIdCheck` /
     `RefreshWatcherCharacterType|Extras`）正好夹在「顾问宠物」与「随从摆位」两个计时点之间，
     而 **115 目标同时定义了 `STS2_111`**（csproj：`STS2_111;STS2_113;STS2_115`）⇒ 手机上这块真的在跑。
   - `WatcherRuntimePatches.TryInstall` / `WatcherOmegaMechanics.TryInstall` 都是
     **「全部 Install 都成功才 `_tried = true`」** ⇒ 只要有一条永远装不上（观者 mod 版本对不上等），
     就每 0.25 秒把整套反射 + Harmony 尝试重跑一遍（手机上 ~345ms/次 ⇒ 4Hz 恒定掉帧 = PPT；
     而且 `BossHandUi.CurrentBoss` 战后不清 ⇒ 出了战斗还在跑 ⇒「退出战斗后依旧保持PPT」）。
   - 修法：整块加 **2 秒闸门**，并且这一块实测仍 >50ms 时**自动退到 10 秒**（打一行日志）；
     每一件各自一个 `SlowStep`（`慢-观者补丁 / 慢-神格特效 / 慢-崩坠藏品 / 慢-Ω机制 / 慢-斗蛐蛐 / 慢-观者角色`），
     下次日志直接点名是哪一件在烧时间。
