# 斗兽场（Colosseum / `mvm`）怪物互殴模式支持

> 状态：**第一步已落地（v0.2.1114）**，第二步（回合推进）待做。
> 用户口径（2026-12-07）：「AB 都做，但 B 不简化意图，不用原版模式，仍使用卡牌意图，
> 与平时玩家在战斗中遇到的应该完全相同，不应该有删减。不要影响正常模式。」

## 一、现状（日志实证，2026-12-07 16:41–16:43 红蓝观 vs 塔罗愚）

```
PLAY WATCHER_RUSHDOWN (cost 1) self=WatcherRushdownBoss(side=Enemy) -> 红蓝观(side=Enemy)
PLAY MYTHIC_FORM     (cost 3) self=FoolTarotBoss(side=Enemy)       -> 愚者(side=Enemy)
⚠ 战斗 84 秒没有任何推进：side=Enemy … 她这一手停在「回合收尾完成(第1回合)」
   场上 Boss：[WATCHER_DIVINITY planReady=False plan=0 turn=1] [FOOL_BOSS plan=0 turn=1]
```

三个事实：

1. **两只 Boss 都在 `Side=Enemy`**，场上 **0 个真人玩家**；
2. **第 1 回合一切正常**：剧本手牌能规划（`剧本手牌(3): [WATCHER_RUSHDOWN, …]`）、能打出、
   力量/姿态等 power 也正常施加 —— 说明影子玩家 / 卡组 / 剧本 / 出牌链本身在竞技场里是好的；
3. 但**攻击目标全落到自己身上**（`BossPlanner.ChooseTarget` 只接受「对面阵营」的生物，
   竞技场里没有对面阵营），且从第 2 回合起 `plan=0`、整场再没推进。

⇒ 结论：**驱动不是问题，「目标」与「回合推进」才是**。

## 二、已做（v0.2.1114）

| 位置 | 改动 | 正常模式影响 |
|---|---|---|
| `Core/ArenaCompat.cs`（新） | `NoRealPlayers`（本场真人玩家数 == 0，按战斗状态缓存）、`OpponentOf`（按 `CombatId` 确定性挑同场另一只非随从怪物） | 无（恒为 false） |
| `Core/BossPlanner.ChooseTarget` | 原有三条路都拿不到对面阵营时，**仅当 `NoRealPlayers`** 才退回 `OpponentOf` 当目标 | 无 |
| `UI/BossSpecialUi` | `NoRealPlayers` 时**不走自绘面板**（那个面板按「有真人玩家」定位 ⇒ 以前跑到右上角、还换了原版框样式） | 无 |
| `UI/BossHandPlayFx` | `NoRealPlayers` 时也启用飞出牌动画（以前只对斗蛐蛐启用 ⇒ 竞技场里牌直接消失） | 无 |

## 三、待做（B 第二步：回合推进）

现象：敌方回合收尾（我们那手 0 张牌也照样收尾）之后，没有任何一方接手 ⇒ 卡死。
两只怪都在 `Enemy` 侧，**没有玩家侧可以交棒**。

候选方向（按优先级）：

1. **看 mvm 的分类**：它把「克隆方」放在哪一侧（`[MVM RunMode] battleMode=classic`，
   还有 `GetTeammatesOf_FactionFixPatch`、`MoveSlots`）。若它本来就打算把一侧当「玩家侧」，
   那我们要做的是**让我们的 Boss 跟着它的分配走**，而不是自己钉死 `Enemy`。
2. **我们自己在竞技场里接管回合推进**：`NoRealPlayers` 且 `Side == Enemy` 时，
   在她这一手结束后主动请求「再跑一次敌方回合」（相当于交替回合），需要确认 `CombatManager`
   的合法入口（`StartCombatInternal` / `RunTurnLoopAfter`），不要硬塞。
3. 若两者都不行：退一步 —— 竞技场里只允许「我方 Boss 做表演赛的一方」，另一只交给 mvm 的原版
   怪物逻辑跑（我们的 Boss 用卡牌，对面用普通招式），这样至少能打起来。

## 四、验证方法

竞技场里打一场，看 `mod_log.txt`：

- 正常：`[CharBoss] 选靶(竞技场): self=… -> 另一只怪（本场没有真人玩家 ⇒ 打同场另一只怪物）`
- 若还卡：会继续打 `⚠ 战斗 N 秒没有任何推进` —— 那时把 `planReady/plan` 与 `turn` 一起看，
  判断是「规划 0 张」还是「回合没交棒」。
