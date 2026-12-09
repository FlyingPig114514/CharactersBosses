# v0.2.1173 待办（用户 2026-12-09 晚：斗蛐蛐实测三条，已定位到文件/行号）

> 上下文已被本会话耗尽，这份是**可直接执行**的清单。当前已部署版本 **v0.2.1172**。

## 1. 添柴战「遗忘之魂」伤害预览在多人里被画成群伤

**位置**：`src/Hooks/Core/BossIntentBuilder.cs:1043-1050`

```csharp
int soulPerHit = RelicDamagePerHit(card, "FORGOTTEN_SOUL", 1);
if (soulPerHit > 0) {
    int soulTotal = soulPerHit * exhausts;
    intents.Add(new RawAttackIntent(BossDamagePredictor.ExtraRowDamage(card, soulTotal)));
}
```

`RawAttackIntent`（`src/Hooks/Patches/RawAttackIntent.cs:53`）= `class RawAttackIntent : SingleAttackIntent`，
而「黑洞」（同文件 `:1057`，真群伤）用的是**同一个类** ⇒ 类本身分不出单体/群伤，
差别只可能来自**意图附带的目�标列表**（多人局有 3 名真人 ⇒ 被画成打全体；单人局只有一个目标 ⇒ 看不出来）。

**要做的**：
1. 对照「卡戎之灰」那一条（同样是「每张消耗 → 单体」）在多人里的显示；若它正常，
   对比两条路径在 `ExtraRowDamage` / 目标列表上的差异（`BossDamagePredictor.cs:1538` 有注释提到
   「所有走 ExtraRowDamage 的行（群蛇形态 / 黑洞 / 速行者 / 卡戎之灰 / 遗忘之魂 / 速射弓 / 烟囱…）」）。
2. 给遗忘之魂这一行**显式只锁她锁定的那一位**（真实口径已在
   `BossRelicHookBridge.RunForgottenSoulAsync`：原版 `Rng.CombatTargets.NextItem` 被收窄成锁定目标），
   让 UI 只能画单体；必要时新增 `RawSingleAttackIntent`（覆盖绘本/label 与目标数）。
3. 顺带核速行者（`:1073-1083`）与黑洞是否同样被画成群伤。

## 2. 斗蛐蛐：女王/火炬头永远用第一回合的意图（回合号不推进）

**证据**（本机 `%APPDATA%\SlayTheSpire2\logs\mod_log.txt`，23:07 那局）：

```
23:07:28 敌方行动入口：PlayPlannedCards（第 1 回合，Plan=4 张）
23:07:36 …（第 1 回合，Plan=0 张）
23:07:40 …（第 1 回合，Plan=0 张）
23:07:44 …（第 1 回合，Plan=0 张）
```

16 秒四次推进、回合号恒为 1 ⇒ 竞技场没有真人玩家侧，`RoundNumber` 的推进链（`StartPlayerTurn`）不跑。

**要做的**：
1. 在 `CombatManager.EndEnemyTurn` 后置（已有 `ArenaPlague*/ArenaShove` 一类挂点可抄）**仅竞技场**推进一次回合，
   并打 `[CharBoss] 竞技场回合推进：N → N+1`；先只验证不干扰 mvm 自己的轮转。
2. 把我们 Boss 的 `TurnNumber` 改成**自己每行动一次 +1**（不再依赖 `RoundNumber`），
   注意与 v0.2.1171 那道「同回合重复推进」闸门（`CharBossMonster.Turn.cs` 顶部）兼容。

## 3. 斗蛐蛐：女王与火炬头叠在一起、行动顺序不对

期望左→右：**火炬头聚合体 → 女王 → 无色储**。

**位置**：`src/Hooks/Patches/BossEnemySpreadPatch.cs`（v0.2.1171 新增的 `SpreadArenaOpponents`）
没生效的原因：mvm 的 `PositionCreaturesWithSlots_Fix` 是**前缀返回 false 直接接管**
`NCombatRoom.PositionCreaturesWithSlots`，我们挂在同一方法的后置很可能没轮到执行（或被覆盖）。

**要做的**：不跟它抢同一个方法 —— 改成我们自己的**帧循环兜底布局**（每场只做一次），
按 `CombatId` 把对面那侧排成 火炬头→女王、我们这侧靠右半场。

## 4. 附带观察

`mod_log` 里 `QUEEN −8.25`（小数伤害）与反复的 `BLK QUEEN +20`：小数伤害不应出现，
查 `BossDamagePredictor` 的预览值是否漏进了真实结算。
