using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Hooks;
using CharacterBosses.Monsters;

namespace CharacterBosses.Patches;

/// <summary>
/// **被击晕（`STUNNED`）的那个回合不要触发「第 N 回合开始时」类遗物**（用户 2026-12-23 实测 + 拍板）。
///
/// ## 现象（用户实测日志，12:52–12:58 那场储君，连击晕十几次）
/// <code>
/// 12:53:55  REGENT_BOSS turn 3                     ← 正常第 3 回合：闪亮口红 +1 力量/+1 敏捷
/// 12:53:58  击晕：本回合不行动 …（TurnNumber=3）    ← 第 1 次击晕
/// 12:54:03  击晕：本回合不行动 …（TurnNumber=3）    ← 第 2 次击晕
/// 12:57:59  她回合开始时 力量=4                     ← 1 + 1 + 1 + 1：第 3 回合那只遗物触发了 3 次
/// </code>
///
/// ## 根因
/// 那几件遗物的判定是**影子玩家的 `PlayerCombatState.TurnNumber`**（反编译）：
/// <code>
/// // SparklingRouge 闪亮口红 / CaptainsWheel 舵盘
/// if (creature == base.Owner.Creature &amp;&amp; base.Owner.PlayerCombatState.TurnNumber == 3) { …+力量/敏捷/格挡… }
/// </code>
/// 而这个值只有在 <c>PrepareTurn</c> 里被 <c>BossHookBridge.AlignTurnNumber</c> 对齐；`PrepareTurn`
/// 又只由 <c>BossThinkState.GetNextState</c>（`RollMove` 时）调。**击晕把移动状态机顶成
/// `STUNNED`（`IsMove == true`）⇒ 下一回合不经过 `ThinkState` ⇒ `PrepareTurn` 不跑
/// ⇒ `pcs.TurnNumber` 一直停在 3** ⇒ 每个被击晕的回合 `== 3` 都成立，遗物反复触发。
///
/// ## 做法（用户 2026-12-23 选「做法二」，并明确一条约束）
/// > 「2 吧，我不希望击晕会导致其跳过某个回合的意图（即产生击晕会改变某个意图并可能导致之前的
/// >   意图一次都没使用让 boss 没法开出关键能力牌导致 boss 本身机制，这是我不希望看到的出现问题）」
///
/// 所以：**只让遗物钩子在「被跳过的那一回合」不成立**，绝不碰剧本意图 ——
///   · 在**敌方侧回合开始**时（`Hook.AfterSideTurnStart`，此时 `NextMove` 已是那一回合真正要执行的招式）
///     判断这一只 Boss 的 `NextMove.Id == "STUNNED"`；
///   · 是的话把**影子玩家**的 `PlayerCombatState.TurnNumber` 置成哨兵 **`-1`**：
///     于是 `TurnNumber == 3`（以及 `<= 1` 那些「第一个回合」判据）在这一回合统统不成立
///     ⇒ 那件遗物只在她**真正开始的第 3 回合**触发一次；
///   · **恢复不用我们管**：她下一个真正开始的回合里 `PrepareTurn → AlignTurnNumber` 会把它写回
///     `boss.TurnNumber`；
///   · `Plan` / `PlanReady` / `boss.TurnNumber` **一个都不动** ⇒ 那一套剧本意图原样留着，
///     「击晕解除：补打待执行计划 N 张（仍是第 N 回合的那一套）」照旧（`BossStunWhileExecutingPatch`
///     与 `PendingStun` / `ApplyPendingStunIfAny` 一字未改）。
///
/// 只对 `Shadow != null` 的 `CharBossMonster` 生效；真玩家、原版怪物一个字节都不碰。
/// </summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.AfterSideTurnStart))]
internal static class StunnedTurnRelicGuardPatch
{
    /// <summary>哨兵值：让「第 N 回合开始时」类判据在被击晕的那个回合全部不成立。</summary>
    internal const int GuardedTurnNumber = -1;

    private static int _logs;

    [HarmonyPostfix]
    private static void Postfix(ICombatState combatState, CombatSide side, IReadOnlyList<Creature> participants)
    {
        try
        {
            if (combatState == null || side != CombatSide.Enemy) return;

            foreach (var creature in combatState.Creatures)
            {
                if (creature?.Monster is not CharBossMonster boss) continue;

                // 这一回合是不是「被击晕跳过」的那一回合：看它真正要执行的招式是不是 STUNNED。
                bool stunned = false;
                try { stunned = string.Equals(boss.NextMove?.Id, "STUNNED", StringComparison.Ordinal); }
                catch { stunned = false; }
                if (!stunned) continue;

                var pcs = boss.Shadow?.PlayerCombatState;
                if (pcs == null) continue;

                int before = CharacterBosses.Core.BossHookBridge.ShadowTurnNumberOf(pcs);
                if (before == GuardedTurnNumber) continue;
                CharacterBosses.Core.BossHookBridge.SetShadowTurnNumber(pcs, GuardedTurnNumber);

                if (_logs++ < 40)
                {
                    var entry = boss.SafeEntryName();
                    int bossTurn = -1;
                    try { bossTurn = boss.TurnNumber; } catch { /* 忽略 */ }
                    Logger.Log($"[CharBoss] 击晕回合（{entry} 第 {bossTurn} 回合）：影子玩家回合号 " +
                               $"{before} → {GuardedTurnNumber} ⇒ 这一回合不触发「第 N 回合开始时」类遗物" +
                               "（她的剧本意图/计划原样保留，下个真正开始的回合照旧补打；" +
                               "下一回合 PrepareTurn → AlignTurnNumber 会把它写回来）");
                }
            }
        }
        catch (Exception e)
        {
            if (_logs++ < 5) Logger.Log("[CharBoss] 击晕回合遮住「第 N 回合遗物」失败（忽略）: " + e.Message);
        }
    }
}
