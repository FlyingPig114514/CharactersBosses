# 联机不同步复盘：2026-12-11 21:22「打击战」三人局（checksum #127）

> 输入：玩家给的两端导出包 + RitsuLib 状态分叉报告（客人侧）。
> 解压位置：`.tmp/desync1211/`（分析用，不进仓库）。
> 涉事版本：**v0.2.1206**（玩家当时装的版本；当时的「血肉骨/招架盾」改动是 1208–1211，与本场无关）。

## 1. 环境

| 项 | 值 |
|---|---|
| 遭遇 | `IRONCLAD_STRIKE_BOSS_ENCOUNTER`（铁甲战士 · 打击战，第一幕） |
| 玩家 | 3 名真人：Hermit（客人本机）、Silent（被她锁定）、Fool |
| 场上 Boss | 1 只 `IRONCLAD_BOSS`，powers = 痛击 / 地狱狂徒 / 扎穿 / 虚弱 / 力量 |
| 其它模组 | Downfall、RitsuLib 0.6.19、BaseLib 3.4.9、亡命之徒(Hermit)、愚者(Fool)、商人阿塔、SpeedX、CombatStatistics、若干皮肤 |
| 版本 | CharacterBosses **0.2.1206**（两端同版本；分叉报告里 mod 清单两端一致） |
| 分叉点 | `checksum #127`，context = **After enemy turn end**，轮次 7 |
| 时间 | 房主 21:22:17 / 客人 21:22:20（本机时钟相差约 3 s，按事件对齐后是同一个点） |

## 2. 实质差异只有三处（RitsuLib 报告）

客人侧报告里 11 个「differing field」，去掉 checksum 自身与 `network.remotePeer` 这类元信息后，实质只有：

| 字段 | 客人（本机） | 房主（远端） | 差 |
|---|---|---|---|
| `creatures[1].block`（Silent） | 23 | 19 | 客人 **+4** |
| `creatures[2].block`（Fool） | 2 | 6 | 房主 **+4** |
| `rng.run.rngs.CombatTargets.counter` | 14 | 12 | 客人多滚 **2** 次 |

其余全部逐字相同：HP（25/81、36/77、47/75、84/200）、全部 buff 与层数、三堆牌、遗物、其它 12 条 RNG 的 counter 与 state。
⇒ **两端总格挡守恒（25 = 25），只是 4 点格挡落在了不同的人身上**；同时客人多消耗了 2 次「随机选目标」。

## 3. 已排除的

1. **不是回合边界状态分叉**：`characterbosses_desync.txt` 里两端的「最近回合快照」共 12 条，
   把 NetId 归一化（客人 P#59bf6b/P#64799e/P#1c4d8b ↔ 房主 P#1527d9/P#895f27/P#37846b）之后
   **逐条完全一致**，直到「轮次 6 侧=Enemy / 轮次 7 侧=Player」都同。分叉只可能发生在**她第 7 回合的结算过程里**。
2. **不是我们的「补随机数」漏做**：两端 `characterbosses_recent.txt` 里
   `自动出牌目标由我们指定（STRIKE_IRONCLAD…）⇒ 已补掉原版那一次 Rng.CombatTargets` 都是 **2 条**，
   `地狱狂徒` 相关行两端也都是 **6 条** ⇒ 这两笔自动出牌两端走的是同一条路（都由我们指定目标 + 补偿一次）。
3. **不是遭遇/阵容/勾选不同步**：`遭遇=IRONCLAD_STRIKE_BOSS_ENCOUNTER`、`阵容指纹[第1场=5E89F1E1 第2场=126E49A8]` 两端一致。

## 4. 客人侧「她第 7 回合」的完整事件序列（日志逐行）

```
21:22:17 敌方行动入口：PlayPlannedCards（第 6 回合，Plan=3 张）
21:22:17 剧本洗牌：已洗她的抽牌堆
21:22:17 成长修正 STRIKE_IRONCLAD×2 + WHIRLWIND，力量=0
21:22:17 地狱狂徒：自动免费打出 STRIKE_IRONCLAD → P#64799e（Silent，被锁定者）
21:22:17 自动出牌目标由我们指定 ⇒ 补掉原版那一次 Rng.CombatTargets        ← 第 1 次补偿
21:22:18 地狱狂徒：自动免费打出 STRIKE_IRONCLAD → P#64799e
21:22:18 自动出牌目标由我们指定 ⇒ 补掉原版那一次 Rng.CombatTargets        ← 第 2 次补偿
21:22:19 PLAY WHIRLWIND (cost 2) → P#64799e；群攻解析到 3 个目标
21:22:19 done WHIRLWIND
21:22:19 出牌阶段结束（1880ms）→ 回合收尾（遗物 0ms / 弃手牌 0ms）
21:22:19 敌方回合结束派发（BeforeSideTurnEnd）：距我们上次回合收尾 +31ms
21:22:19 重建手牌：清掉上一批「打击」旧牌 2 张
21:22:19 地狱狂徒：PERFECTED_STRIKE 已登记为本回合自动免费打出     ← 已经开始规划**下一回合**
21:22:19 剧本手牌(3): [PERFECTED_STRIKE+,DEFEND_IRONCLAD,DEFEND_IRONCLAD]
```

⚠ 最后几行非常可疑：**「After enemy turn end」这道校验和（#127）打下去的那一刻，我们已经在做下一回合的手牌重建/规划了**
（`重建手牌` + `地狱狂徒登记` + `剧本手牌`）。这类「在同步窗口里写下一回合状态」正是历史上多次不同步的形态：
一旦两端这一段落在校验和的前/后不同侧，校验和就会抓到两个不同阶段的战斗状态。

## 5. 结论（已定案，v0.2.1212 已修）

三处差异**是同一个 bug**：地狱狂徒自动打出的 2 张 STRIKE_IRONCLAD，其中**一次的目标没按我们填的走**。

对账（她第 6 回合出手前两端快照：HERMIT 10 / SILENT 33 / FOOL 12，Boss 84/200）：

- STRIKE_IRONCLAD 6 伤，她身上 `WEAK_POWER:1` ⇒ 6 × 0.75 = **4**（日志里能看到 `HP … −4.5`）；
- WHIRLWIND 2 费 ⇒ 2 段 ×「牌面 5 − 虚弱 1 = 3」⇒ 每人 **6**；
- 客人端的 `效果追踪` 能逐点对上：FOOL 12→8→5→2、SILENT 33→29→26→23、HERMIT 10→7→4；
- 房主端（无 `效果追踪`，但被 RitsuLib 的 remote 值锁死）：HERMIT 10→4（与客人相同）、
  FOOL 12→6（**只吃 WHIRLWIND，没吃那 4 点**）、SILENT 33→19（**吃了两次 4 点** + WHIRLWIND）。

⇒ 两端唯一的分歧：那 2 次 4 点伤害里，**一次在客户端打了 FOOL，在房主打了 SILENT**。
因为 4 点全被格挡吸收，所以**血量完全一致、只有格挡差分**——这正是 RitsuLib 报告的形态。

决定性证据（客人端 `效果追踪` 的伤害栈）：

```
[21:22:17] HP Fool   −0（格挡 12 HP 36/77）← CreatureCmd.GetDamageResults_Patch1 < CardCmd+<AutoPlay>d__0.MoveNext_Patch1 < CardCmd.AutoPlay_Patch9
[21:22:18] HP Silent −0（格挡 33 HP 25/81）← 同上
```

即两次自动出牌**都在 `AutoPlay` 内部结算**，其中一次的靶是 Fool —— 而两端日志都写着「补成玩家侧 SILENT」。

随机数对账（正好差 2）：

| | 我们的补偿燃烧 | 原版 `AutoPlay` 内部 `NextItem` | 合计 |
|---|---|---|---|
| 房主 | 2 次（日志有） | **0**（填的 target 生效） | 2 |
| 客人 | 2 次（日志有） | **2**（填的没生效 ⇒ 原版自己滚） | 4 |

⇒ **真因**：`HellraiserPlays` 传 `target: null`，靠 `AutoPlayTargetForRealPlayerPatch` 前缀填靶 +
`AutoPlayTargetRngParity` 补消耗；**这条链在某一端会悄悄失效**（填的值没到牌上），一失效就双错：
打错人 + 两端次数差。

**v0.2.1212 的修法**：把目标**直接传进 `CardCmd.AutoPlay`**（原版只有 `target == null` 才滚随机
⇒ 两端都 0 次，不再需要补偿）；`HellraiserPlays` 与 `FoolTheFoolOrderedPatch` 都已改。
另加「随机数指纹」诊断（每次补偿打 `补 CombatTargets {before}→{after}（候选 N 个）`，
拿不到 `Rng` 时报 `没有补`）。

**仍未定案**：为什么客户端那次填的 target 会失效（`AutoPlay` 上挂了 9 个补丁、执行顺序敏感？
补消耗用的 `HittableEnemies` 与 `AutoPlay` 内部不是同一时点？）。下一份日志靠「随机数指纹」定性。

## 5b. 当时（修正前）的两个可疑机制

1. **回合末/回合初的手牌重建与规划落在 checksum 窗口内**（见 §4 末尾）。它既会改她的牌堆/计划，
   也可能顺带产生 `Rng.CombatTargets` 消耗（`地狱狂徒` 走 `CardCmd.AutoPlay(card, null)` ⇒ 每次滚一次随机目标），
   一旦一端在校验和前、另一端在校验和后，就会出现「客人多滚 2 次」这种特征。
2. **Fool 玩家身上的原版「招架盾」**（`PARRYING_SHIELD` 在 Fool 的遗物里）：玩家侧回合结束时
   若持有者格挡 ≥ 10 就会 `Rng.CombatTargets.NextItem(HittableEnemies)` 滚一次、并打 6 点无来源伤害。
   它同样是一个「回合边界 + 随机目标」的组合，且触发条件取决于**当时的格挡值**（本轮 Fool 的格挡恰好从 10 → 12 跨过门槛）。

## 6. 还需要的证据（已向玩家索取）

1. **房主侧**的 `ritsulib_state_divergence_*.zip`（RitsuLib 两端都会生成一份，这次只给了客人侧）
   —— 有了它就能把 §2 那张表从两个方向对一遍，确认 4 点格挡到底是「谁给谁」。
2. **房主侧**覆盖 21:22:17–21:22:19 的日志：这次给的房主 `characterbosses_recent.txt` 只到 **21:21:16**，
   `characterbosses_trace.txt` 只到 **21:22:13**，恰好缺了分叉那两秒。
3. 若可复现：请玩家换到 **v0.2.1211** 再打一场同遭遇，并把两端 `characterbosses_desync.txt` 都发来。

## 7. 下一步（未实施）

- 审计「她回合结束 → 下一回合规划」这一段在我们代码里的落点（`CharBossMonster` 回合收尾 + `BuildHand`），
  确认所有写状态的调用都在**两端必经的同步点**（`PrepareTurn` / `PerformMove`）里，不在 `BeforeSideTurnEnd` 附近。
- 若确认是 `HellraiserPlays` 的 `AutoPlay(card, null)` 在回合末被调用，考虑给它也走
  `AutoPlayTargetRngParity` 同一套「次数恒定」的写法，或把它挪进正常出牌阶段。
