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
