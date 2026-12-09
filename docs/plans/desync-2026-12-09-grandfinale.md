# 2026-12-09 华丽猎（SILENT_GRAND_FINALE）联机不同步 —— 日志分析

> 输入：玩家两份反馈包 `characterbosses_report_20261209_204222.zip` / `…204349.zip`（里面各含
> `characterbosses_desync.txt`、`_recent.txt`、`_trace.txt`、`_stall.txt`）。
> 解包在 `tools/tmp/desync1`（客人端）与 `tools/tmp/desync2`（房主端，摘要行写 `本机=Host`）。
> 只读分析，**本次未改任何代码**。

## 1. 场次

| 项 | 值 |
|---|---|
| 时间窗 | 20:40:35 – 20:43:44（客人端日志止于 20:41:53） |
| 遭遇 | `SILENT_GRAND_FINALE_BOSS_ENCOUNTER`（本幕存档 Boss 槽=同一个，`是我们=是`） |
| 人数 | 4（`P#1b7bba` 房主、`P#01cb7a` Hermit、`P#9299a9`、`P#d3f659`） |
| 场上我方 Boss | SILENT_BOSS / DEFECT_BOSS / NECROBINDER_BOSS / REGENT_BOSS（另加 OSTY） |
| 锁定分配 | SILENT→P#d3f659｜DEFECT→P#9299a9｜NECROBINDER→P#1b7bba｜REGENT→P#01cb7a |

## 2. 不同步报告的节拍

三簇，每簇两条（间隔 1–2 秒）：

```
20:41:12 / 20:41:14     轮次 1
20:41:52 / 20:41:54     轮次 1
20:43:35 / 20:43:37     轮次 1
```

簇间隔约 40 秒 ⇒ **几乎每回合都报一次**，而且「轮次」一直显示 1（报告时的轮次计数）。
`原版分叉点` 行只说明是谁报的（`StateDivergenceMessage`），不含分叉字段。

## 3. 已经排除：本能反应（她真实牌堆的变异）

- 两端「本能反应：… 打出攻击牌」逐条对比：**20:41:51 之前完全逐字相同**
  （卡名 `HERMIT-DEADEYE / STRIKE_HERMIT / HEADSHOT`、丢弃牌、抽到的牌、手牌/抽牌堆/弃牌堆计数、`第 N 次` 全同）。
- 条数差（房主 12 条 / 客人 8 条）**只是文件截断**：客人 `_recent.txt` 末行 20:41:53，房主到 20:43:44；
  房主多出来的 4 条时间戳是 20:43:19/26/32/34，客人那份日志根本没写到那时候。
- 同一时刻的其余摘要行两端也一致：`多人阵容`指纹、每名玩家的牌堆四堆、锁定图标、HP/格挡、
  各 Boss 的 HP/格挡/手牌/抽/弃/耗/能量/星/**计划**。
- 唯一差异都是**预期内**的：
  1. 角色头行（房主/客人）；
  2. `房主结论=未收到` vs `已收到(SILENT_GRAND_FINALE)`（房主不收自己的广播）；
  3. 客人自存档槽仍写 `AEONGLASS_BOSS` —— 这是 **v0.2.237 起「客人端不写同步状态」**的设计
     （`BossSlotPatches.cs` 有两处 `if (Core.NetRole.IsGuest) return;`），不是 bug。

⇒ **她的牌堆/计划/意图不是分叉点**，用户看到「一打攻击牌就不同步」只是时间上的相关性
（攻击牌就是唯一会触发她反应的东西，也是那一秒里唯一发生的事）。

## 4. trace 里能看到的异常（都不是本次证据）

`desync2`（房主）trace 里异常量远大于客人：141× 未观察 NRE、114× `ObjectDisposedException`、
28/26× `MonsterModel.get_Creature/get_CombatState`「Creature was accessed before it was set」、
14× `PaelsLegion.AfterSideTurnStart` NRE、18× `OrbModel.ModifyOrbValue` NRE 等。

但 `GameAction PlayCardAction … is in invalid state Finished!` 那 12 条**属于别的场次**
（16:05:40–16:06:24 的 `CARD.CHARGE`、20:06–20:08 的 `HERMIT-COVET / MAD_SCIENCE`），
**不在 20:41 窗口**，不能用来解释这次分叉。

## 5. 结论

我们自己的状态（她真实牌堆、计划、意图、HP、buff 数值、锁定关系、Boss 槽）两端**一致**，
原版 `ChecksumTracker` 仍然分叉 ⇒ 分叉落在**我们的摘要没有 dump 的东西**上。候选（按可能性）：

1. **buff/power 的列表顺序**（我们的摘要把 buff 按名字排序后输出，顺序差异会被藏掉）；
2. **Creature / CombatId 的顺序**、OSTY 等召唤物的登记顺序；
3. **遗物状态**（我们完全不 dump）；
4. **RNG 计数 / seed**（我们在 `AfterCardPlayed` 里改牌堆、还调了 `ReplanFromRealHand`，
   只要有一端多/少消费一次，整局就分叉）；
5. 牌 `UniqueId` / `CombatId` 的分配次序。

另外这些老记录里**场上根本没有我方 Boss** 的普通战斗也在报不同步
（`SEAPUNK_WEAK`、`NIBBITS_NORMAL`、`SKULKING_COLONY_ELITE`、`MECHA_KNIGHT_ELITE`、
`TERROR_EEL_ELITE`、`DECIMILLIPEDE_ELITE`、`TURRET_OPERATOR_WEAK`、`SLUDGE_SPINNER_WEAK`、`ENTOMANCER_ELITE`），
说明这套「每回合报一次」的分叉在本整合包里是**常态**，不一定是华丽猎或某个 Boss 引入的
（本局还同时装了 Hermit 角色、RitsuLib、斗兽场 mvm 等）。

## 6. 下一步

- **A（最省事，最决定性）**：下次复现时两端各打包
  `%APPDATA%\SlayTheSpire2\logs\godot.log` + `mod_log.txt`。
  原版 `StateDivergenceMessage` 的**具体分叉字段**只写在 godot.log 里，我们这四件套拿不到。
- **B（我们马上能做）**：给「不同步状态摘要」补上会进 checksum、但现在没 dump 的项：
  ① buff **原顺序**（不排序）；② Creature 列表 + `CombatId`；③ 遗物计数/关键遗物；
  ④ RNG 计数或 seed 摘要。这样下一次反馈自带答案。
- **C**：若 A/B 指向「与角色 Boss 无关」，则按「多人 + 其他 mod」方向排查，不折腾 Boss 逻辑。

---

## 7. ★ 2026-12-09 追加：玩家给了 `godot (7).log`（其中一人的），**分叉点已定案**

原版日志里终于有了 `LOCAL STATE DUMP` / `REMOTE STATE DUMP` 全文（各 281 / 292 行），
逐行 `Compare-Object` 后：**两次不同步的差异字段完全一样**（说明 100% 可复现）：

```
Context: finished action execution PlayCardAction card: CARD.HERMIT-HEADSHOT (7143318) index: 9 targetid: 3
Local: 1027113684. Remote: 3322323092.          ← 第一次（checksum ID 1396）
Context: finished action execution PlayCardAction card: CARD.HERMIT-HEADSHOT (31368993) index: 9 targetid: 3
Local: 348380112. Remote: 1751211504.           ← 第二次（checksum ID 27）
```

**触发时机 100% 稳定：被华丽猎锁定的隐士（Hermit）用「爆头 HEADSHOT」打她（targetid 3 = 静默猎手）。**
（godot 用 UTC，`12:41:08` = 本地 `20:41:08`，正好是 mod_log 里 20:41:11 那条「本能反应：HERMIT-HEADSHOT」后 1 秒。）

差异**只有 6 行**，全是 HP/格挡：

| 对象 | LOCAL（铁甲战士客户端） | REMOTE（隐士 = 房主侧？） |
|---|---|---|
| 隐士玩家（…781）格挡 | **65** | **72** |
| 瓦皮 A（…068 的） | **23/30** | **30/30** |
| 瓦皮 B（铁甲战士的） | **23/30** | **30/30** |
| 静默猎手（我们的 Boss）格挡 | **0** | **3** |
| `RELIC.WUPPY` ×2 的 `CurrentHp` | **23** | **30** |

**其余全部逐字相同**，包括：
- 每只生物的 **power 列表（含顺序）**、层数（`INSTINCT_REACTION_POWER:1` 两端都在）；
- 三名玩家的**整副牌**（手牌/抽牌堆/弃牌堆/消耗堆，逐张 `SerializableCard` 连 Floor/关键词/附魔）；
- 所有 **RNG counter**（`Shuffle:129`、`CombatTargets:45`、`MonsterAi:11`、`CombatCardSelection:92`…）与玩家种子。

⇒ **结论彻底确定**：
1. 我们的「本能反应」改她的真实牌堆**不是**分叉点（牌堆、RNG 计数两端全同）；
2. 分叉在**「瓦皮（Wuppy）替伤链」**上 —— 与 v0.2.1046 已修过一次的
   「`WUPPY 6/30 vs 0/30`、`CombatTargets 2 vs 1`」是**同一族**问题（`BossAttackRealPlayersOnlyPatch`
   与 `CombatSidePatches` 里那两处「按固定键排序」的注释）；
3. 差异全是「一端扣了格挡/宠物血，另一端没扣」，说明**同一次伤害在两端被分配给了不同对象**
   （宠物 vs 格挡 vs 本体），即**替伤链的候选顺序不确定**；
4. 我们的不同步摘要之所以看不出这条，是因为它只打「敌人 + 真人玩家本人」，
   **玩家的宠物（瓦皮/奥斯提/地精替身）从来没被 dump 过**。

## 8. 本版（v0.2.1168）已落地的诊断补强

`Patches/DivergenceStateProbe`：
- 新增 `| 全体:` —— 按 `Creatures` **原顺序**列每只生物 `CombatId:名称=HP/Max+格挡`（**宠物/召唤物也算**，
  正是这次真正分叉的那几项）；
- buff 原顺序（`|O:[…]`，仅当与排序结果不同）；
- 玩家遗物清单（`|遗物:件数:条目…`）；
- `| 随机:` —— 战斗内/本局两个 `Rng` 的全部数值属性。

## 9. 下一步（替伤链）

- 需要**两端完整 `mod_log.txt`**：里面本该有 `WuppyRedirectTracePatch` 的
  「瓦皮承伤诊断：… props=… 瓦皮HP=… 主人=… ⇒ 转给瓦皮/不挡」每一条 —— 那才能看出两端把同一次伤害分给了谁。
  （这次两份反馈包的 `_trace.txt` 是异常环，里面 0 条「瓦皮」记录。）
- 若确认是顺序问题 ⇒ 照 v0.2.1046 的做法，把替伤链的**候选列表按 `CombatId` / `NetId` 固定排序**，
  并且**每只瓦皮只能吃自己主人的伤害**（不能让 A 的伤害落到 B 的瓦皮上）。


## 10. 2026-12-09 21:26 复现（v0.2.1168 装机后，两端日志齐全）—— 真正的病灶浮出来了

输入：`godot (8).log`（客人 76561199074363039）、`godot (9).log`（**房主** 76561199210246781）、
两份反馈包 `…_212649.zip` / `…_212856.zip`（都已确认跑的是 v0.2.1168）。两次不同步都是 checksum **ID 27**，
房主端连报两个客人都跟自己不一致，最后把两人都踢了（`Disconnecting peer … reason: StateDivergence`）。

### 10.1 同一个校验点的两端状态差（同 6 项，与上次一模一样）

| 对象 | 房主 | 客人 |
|---|---|---|
| 隐士（P#01cb7a）格挡 | **59** | **52** |
| 瓦皮 #7（P#9299a9 的） | **30/30** | **23/30** |
| 瓦皮 #8（P#1b7bba 的） | **30/30** | **23/30** |
| 静默猎手（我们 Boss #3）格挡 | **3** | **0** |
| `RELIC.WUPPY` ×2 `CurrentHp` | **30** | **23** |

### 10.2 ★ 关键：`瓦皮承伤诊断` 两端逐条归类后，**次数根本不一样**

同一秒（21:26:06 / 21:26:07）、同一批事件：

| 事件 | 房主端 | 客人端 |
|---|---|---|
| 铁甲战士#5 → P#1b7bba#2：**转给瓦皮**（P#1b7bba 自己的瓦皮） | **4 次** | **11 次** |
| 铁甲战士#5 → P#1b7bba#2：死瓦皮 ⇒ 不挡 | 8 | 15 |
| 铁甲战士#5 → P#1b7bba#2：P#9299a9 的瓦皮 ⇒ 不挡 | 8 | 11 |
| 静默猎手#3 → P#01cb7a#0：死瓦皮 ⇒ 不挡 | 8 | **3** |
| 静默猎手#3 → P#01cb7a#0：P#1b7bba / P#9299a9 的瓦皮 ⇒ 不挡 | 6 / 6 | **0 / 0** |

⇒ **同一次「我方 Boss 出招」在两端被结算成了不同段数**（一次攻击一端 11 段、另一端 4 段；
静默猎手那边一端 20 条评估、另一端 3 条）。替伤链本身（v0.2.1046 那个排序问题）
**不是**这次的原因 —— 决定「转给瓦皮」的次数都不一样。

### 10.3 由此得到的定性

1. 我方 Boss 的出招**不是逐端可复现的**：段数/次数两端不同 ⇒ 落到玩家/瓦皮的伤害分配不同 ⇒ 格挡与宠物血量分叉；
2. checksum 只在「动作边界」取样，而我方 Boss 的出招是**本地脚本执行**、不经过网络动作 ⇒
   分叉要等到玩家下一张牌结算完才被取样到 ⇒ **看起来像「玩家一打攻击牌就不同步」**，
   实际分叉发生在**我方 Boss 的回合**（这次是 21:26:06 那一段）；
3. 因此上次给的「瓦皮替伤链顺序」方向只对了一半：顺序已经固定（v0.2.1046），**但段数不固定**。

### 10.4 下一步（v0.2.1169 计划）

给出招加一个**逐段明细**探针（同一回合两端逐段对齐）：每一段伤害打一条
`出招明细：第 N 段｜出牌者=…｜牌=…｜目标=…｜CombatId=…｜数值=…｜props=…`，
其中 N 是该次出招内的自增序号。两端把同一回合的这串对齐，就能立刻看出
「多出来的是哪一段、打给谁」—— 有了它才能定位是「多段牌的 hits 算错」还是「一次出招被结算两遍」。

## 11. ★ 2026-12-09 23:24 复现（godot 10/11 两端齐全）——**根因锁定：收窄窗口跨 await**

同一事件（`After player turn phase one end`，两端镜像校验和）、两端 dump 均 280 行，差异只有 6 行：

| 字段 | 房主 | 客人 |
|---|---|---|
| 隐士（P#01cb7a） | 69/75 格挡 **59** | 69/75 格挡 **52** |
| 瓦皮 A | **30/30** | **23/30** |
| 瓦皮 B | **30/30** | **23/30** |
| 静默猎手 | 481/550 格挡 **3** | 481/550 格挡 **0** |
| `RELIC.WUPPY` ×2 | 30 | 23 |

**Hermit 的 HP 两端完全一致（69/75）**，没有任何 0 血/判定死亡的差异 ⇒ 「系统判定 hermit 死亡」不成立。
真正露出来的是**随机数消耗次数不同**：同一事件 `RNG counter CombatTargets` = **244（房主） vs 246（客人）**，
客人多滚 2 次 ⇒ 多出来的随机目标伤害落到不同人身上（隐士的瓦皮已 0/30，所以他只掉格挡）。

**根因**：`HittableEnemiesSidePatch.PushNarrowTo/PopNarrowTo` 是**本机静态状态、不联网**，
而 `Core/StampedePlays`（惊逃）把它**跨 `await CardCmd.AutoPlay(...)`** 包住。那段 await 期间
原版牌效（闪电球 / 暗黑球 / 蛇形形态 / 招架盾… 全都走 `Rng.CombatTargets.NextItem(HittableEnemies)`）
在窗口里跑 ⇒ 一端「收窄着」、另一端没有 ⇒ 走到的分支不同 ⇒ **随机数消耗次数不同** ⇒ 分叉。

**修法（v0.2.1173 已装机打包）**：惊逃不再动 `HittableEnemies` —— 目标本来就显式钉成
「她锁定的那位」并直接传给 `AutoPlay`。`PushNarrowTo` 现在**没有任何调用点**。
判据：复测后两端 `RNG counter CombatTargets` 必须相等。

> 后续若再出现同类现象，先查「本机静态状态是否跨 await」：`HittableEnemiesSidePatch` 的窄化、
> `BossUiTuning` 缓存、`ArenaCompat` 的 200ms 节流都属这一类。

## 12. v0.2.1174：把我们自己的「本机随机」全部清掉（同类根因的第二批）

沿用「两端随机数消耗次数 / 结果必须一致」这条判据，全仓扫真实代码（排除注释行）后，
本模组自己的随机只剩三处，两处会改真实状态且用的是 **`Rng.Chaotic`（本机随机、不联网）**：

| 位置 | 原写法 | 后果 | 现在 |
|---|---|---|---|
| `Powers/BossOmnisciencePower`（通晓万物） | `Rng.Chaotic.NextInt(draw.Count)` | 两端从玩家抽牌堆**弃掉不同的牌** | `NetId + RoundNumber + 张数` 取模，两端同一张、零随机消耗 |
| `Powers/NeowBlessingSpecialPower`（涅奥的祝福·猎人） | `Rng.Chaotic.NextInt(4)` | 两端把手牌最高费定成**不同费用** | 同上取模，两端同一费用 |
| `WatcherLessonLearnedSafePatch` | `Rng.Niche.NextItem(cands)` | `Niche` 是**共享且带计数器**的同步 RNG，两端各跑一次即一致 | 保留不动 |

**排查口径（下次直接照这个查）**：
1. 共享 RNG（`RunState.Rng.*`，godot dump 里带 `RNG counter` 的那些）—— 只查「两端消耗次数是否相同」；
2. `Rng.Chaotic` / `System.Random` / `Guid` / 时间戳 —— **一律不许影响真实状态**，必须换成同步状态的纯函数；
3. 跨 `await` 的本机静态状态（v0.2.1173 的 `PushNarrowTo`）—— 同样会让原版随机分支走岔。

验收仍未完成：需要玩家用 **v0.2.1174** 复测同一局，两端 `godot.log` 的 `RNG counter CombatTargets` 相等且无 `StateDivergence`。

## 13. 审计收口（v0.2.1174 后逐项核对结论）

目标里点名的三处，逐项核对结果：

| 目标项 | 位置 | 结论 |
|---|---|---|
| `StampedePlays.PickCards` 兜底是否用随机 | `Core/StampedePlays.cs:121-190` | **干净**：①剧本点名 → ②手里顺序 → ③复制牌，全确定性，**没有任何 RNG** |
| `HittableEnemiesSidePatch.PushNarrowTo` 收窄期间 | 全仓 | **已无调用点**（v0.2.1173 把惊逃那处去掉后，只剩定义 `CombatSidePatches.cs:543`） |
| 所有 `AutoPlay(card, null)` 通道 | 见下表 | 剩余 2 处**故意保留**，且两端**各滚一次、次数相同**，不构成分叉 |

剩余 `AutoPlay(…, null)` 的判定：

| 位置 | 为什么保留 |
|---|---|
| `Core/HellraiserPlays.cs:110` | 用户 2026-11-08 明确要求「原版那种铁山靠 + 脚下浮刀」的演出；v0.2.485 实测**传显式目标会把出牌动画顶掉**、v0.2.488 又证实压制动画会卡住出牌链 ⇒ 必须保持 `null`。原版在此滚一次 `CombatTargets`，两端各一次 ⇒ 对称 |
| `Patches/FoolTheFoolOrderedPatch.cs:72` | 塔罗愚「愚者」按剧本顺序自动打出，目标交给原版；同样两端各一次 ⇒ 对称 |

`BossPiles.cs:422`（奇巧自动打出）已是 `BossPlanner.ChooseTarget` 算出的**确定性**目标；
`CharBossMonster.cs:1375/2306`、`ShivPlays`、`RainbowMimic` 均传显式目标。

**代码侧到此为止；剩下只有实测验收**：v0.2.1174 复测后两端 `RNG counter CombatTargets` 相等、无 `StateDivergence`。

## 14. v0.2.1175：墙钟不许决定状态（第二轮同族根因）

两端 dump 里差 **7 点格挡**这个数字终于对上了：`HibernateFrostBlockPatch.OwnFrostInFlight` 用
`Time.GetTicksUsec()` 卡 **1.5 秒窗口**判断「这笔格挡是不是玩家自己那颗冰球发的」，
而它决定的是**拦不拦**（拦住 ⇒ 改发给我方 Boss；放行 ⇒ 给玩家）—— 直接改状态。
两端帧时序不同，同一笔格挡可能一端还在窗口内、另一端已出去 ⇒ 一端转给 Boss、另一端发给玩家 ⇒ 分叉。

改成纯状态判据：记 `(RoundNumber, PassiveVal, EvokeVal)`，同回合内数值对得上才放行，换回合即作废。

### 全仓墙钟审计结果（`Environment.TickCount64` / `Time.GetTicksUsec` 共 60+ 处）

| 类别 | 例子 | 处理 |
|---|---|---|
| **会改状态** | `HibernateFrostBlockPatch.OwnFrostInFlight`（1.5s） | ✅ 本轮已改确定性 |
| 只影响竞技场选靶 | `ArenaCompat.AutoFocus` / `ArenaFocus`（200ms 节流） | 竞技场专用，暂留（若斗蛐蛐也报不同步再改） |
| 只影响压队列/演出 | `StrayBossCardQueuePatch`（120s）、`SideTurnEndTimingPatch`、`BossFrameTick` | 不影响战斗状态，留 |
| 纯计时/日志/UI | `SafeLogPatch`、`StallWatchdog`、`BossBgm`、各种 `Stopwatch` | 无需处理 |

**通用口径（写进记忆）**：任何「用墙钟决定是否改战斗状态」的地方，联机两端都可能不一致；
`Rng.Chaotic`、`System.Random`、`Time.GetTicksUsec`、`TickCount64` 一律只能用于演出/节流，不能用于状态判定。
