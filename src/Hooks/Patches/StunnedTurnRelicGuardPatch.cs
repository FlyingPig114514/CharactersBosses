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
/// **被击晕（`STUNNED`）的那个回合不要触发「第 N 回合开始时」类遗物**，
/// 而且这件遗物要落在**第一个不被击晕的第 N 回合**（用户 2026-12-23 实测 + 两次订正）。
///
/// ## 现象（用户实测日志）
/// <code>
/// 12:53:55 REGENT_BOSS turn 3                  ← 正常第 3 回合：闪亮口红 +1 力量/+1 敏捷、船舵 +18 格挡
/// 12:53:58 击晕：本回合不行动 …（TurnNumber=3）← 第 1 次击晕
/// 12:54:03 击晕：本回合不行动 …（TurnNumber=3）← 第 2 次击晕
/// 12:57:59 她回合开始时 力量=4                  ← 1 + 1 + 1 + 1：遗物触发了 3 次
/// </code>
///
/// ## 根因
/// 那两件遗物的实现是 **`RelicModel.AfterBlockCleared(Creature)`**（反编译）：
/// <code>
/// // SparklingRouge 闪亮口红 / CaptainsWheel 船舵
/// if (creature == base.Owner.Creature &amp;&amp; base.Owner.PlayerCombatState.TurnNumber == 3) { … }
/// </code>
/// 而影子玩家的 `pcs.TurnNumber` 只在 `PrepareTurn` 里被 `BossHookBridge.AlignTurnNumber` 对齐；
/// 击晕把移动状态机顶成 `STUNNED`（`IsMove == true`）⇒ 下一回合不经过 `BossThinkState`
/// ⇒ `PrepareTurn` 不跑 ⇒ `pcs.TurnNumber` 一直停在 3 ⇒ 每个被击晕的回合都再触发一次。
///
/// ## 做法（v0.2.1577 第一版 → v0.2.1578 订正）
///   · **v0.2.1577** 只挂 `Hook.AfterSideTurnStart` 的**后置**把 `pcs.TurnNumber` 压成哨兵 `-1`；
///     用户复测：「由于在第三回合击晕了他，他只在他的**首个第三回合**获得了力量和敏捷」
///     —— 因为那两件遗物挂在 **`AfterBlockCleared`** 上，格挡结算比 `AfterSideTurnStart` **更早**
///     ⇒ 哨兵还没压下去，遗物已经触发过了。
///   · **v0.2.1578**：把哨兵**提前**压下去 ——
///       ① `Hook.AfterBlockCleared` **前缀**（遗物就是挂在这里）—— 那一下就是她回合开始清格挡的时刻；
///       ② `Hook.BeforeSideTurnStart` **前缀**（敌方侧）—— 兜住其它挂 `BeforeSideTurnStart` 的「第 N 回合」；
///       ③ `Hook.AfterSideTurnStart` **后置**保留（兜住挂在这里的）。
///     哨兵只在「这一只 Boss 的下一招是 `STUNNED`」时压；**被击晕的回合不推进回合号**
///     （`PrepareTurn` 在那种回合不跑，`TurnNumber` 自然停在 N）⇒ 下一个**真正开始**的回合
///     仍然是第 N 回合（`PrepareTurn → AlignTurnNumber` 写回 N）⇒ 遗物落在那时、只触发一次，
///     预览（`闪亮口红：她第 3 回合的格挡还没清 ⇒ 预览先补 1 点力量` 那套）也就对得上了。
///   · **不动** `Plan` / `PlanReady` / `boss.TurnNumber`、不动 `BossStunWhileExecutingPatch` 与
///     `PendingStun`（用户口径：击晕不许吞掉剧本意图）。
///
/// 只对 `Shadow != null` 的 `CharBossMonster` 生效；真玩家、原版怪物一个字节都不碰。
/// </summary>
[HarmonyPatch]
internal static class StunnedTurnRelicGuardPatch
{
    /// <summary>哨兵值：让「第 N 回合开始时」类判据在被击晕的那个回合全部不成立。</summary>
    internal const int GuardedTurnNumber = -1;

    private static int _logs;

    /// <summary>这一只 Boss 的下一招是不是 `STUNNED`（= 这一回合会被击晕跳过）。</summary>
    private static bool IsStunnedTurn(CharBossMonster boss)
    {
        try { return string.Equals(boss.NextMove?.Id, "STUNNED", StringComparison.Ordinal); }
        catch { return false; }
    }

    /// <summary>把影子玩家的回合号压成哨兵（幂等；仅在「被击晕的回合」生效）。</summary>
    private static void TryGuard(CharBossMonster? boss)
    {
        try
        {
            if (boss == null) return;
            var pcs = boss.Shadow?.PlayerCombatState;
            if (pcs == null) return;

            int cur = CharacterBosses.Core.BossHookBridge.ShadowTurnNumberOf(pcs);

            // ★★ v0.2.1579（用户 2026-12-23：「不对啊，闪亮口红怎么直接不触发了」）：
            //   被击晕的那个回合把哨兵压下去之后，**下一个真正开始的回合**如果不还原，
            //   那件遗物就永远看不到 `TurnNumber == 3` ⇒ 一次都不触发。
            //   而那个「真正开始的回合」因为计划被沿用、`PrepareTurn` 不再跑
            //   ⇒ `AlignTurnNumber` 也不会被调到 —— 所以**还原也得我们自己做**：
            //   只要这一刻不是被击晕的回合（`NextMove.Id != STUNNED`）而回合号还压在哨兵上，
            //   就把它写回 `boss.TurnNumber`（这里在 `AfterBlockCleared` 前缀里做 ⇒ 抢在遗物之前）。
            if (!IsStunnedTurn(boss))
            {
                if (cur == GuardedTurnNumber)
                {
                    CharacterBosses.Core.BossHookBridge.AlignTurnNumber(boss, pcs);
                    int back = CharacterBosses.Core.BossHookBridge.ShadowTurnNumberOf(pcs);
                    if (_logs++ < 60)
                    {
                        Logger.Log($"[CharBoss] 击晕结束后的第一个真回合（{boss.SafeEntryName()}）：影子玩家回合号 " +
                                   $"{GuardedTurnNumber} → {back} ⇒ 「第 N 回合开始时」类遗物回到这一刻触发（只这一次）");
                    }
                }
                return;
            }

            int before = cur;
            if (before == GuardedTurnNumber) return;
            CharacterBosses.Core.BossHookBridge.SetShadowTurnNumber(pcs, GuardedTurnNumber);

            if (_logs++ < 60)
            {
                int bossTurn = -1;
                try { bossTurn = boss.TurnNumber; } catch { /* 忽略 */ }
                Logger.Log($"[CharBoss] 击晕回合（{boss.SafeEntryName()} 第 {bossTurn} 回合）：影子玩家回合号 " +
                           $"{before} → {GuardedTurnNumber} ⇒ 这一回合不触发「第 N 回合开始时」类遗物" +
                           "（她的剧本意图/计划原样保留；这件遗物落到她**第一个不被击晕**的该回合，" +
                           "那时 PrepareTurn → AlignTurnNumber 会把回合号写回来）");
            }
        }
        catch (Exception e)
        {
            if (_logs++ < 5) Logger.Log("[CharBoss] 击晕回合遮住「第 N 回合遗物」失败（忽略）: " + e.Message);
        }
    }

    /// <summary>
    /// ★ v0.2.1578 主闸门：`Hook.AfterBlockCleared` **前缀** ——
    /// 闪亮口红 / 船舵 就挂在这个钩子上（`RelicModel.AfterBlockCleared`），
    /// 而「她回合开始清格挡」这一刻比 `AfterSideTurnStart` **更早** ⇒ 必须在这里就把哨兵压下去。
    /// </summary>
    [HarmonyPatch(typeof(Hook), nameof(Hook.AfterBlockCleared))]
    internal static class AfterBlockClearedPrefix
    {
        [HarmonyPrefix]
        private static void Prefix(ICombatState combatState, Creature creature)
        {
            try
            {
                if (creature?.Monster is CharBossMonster boss) TryGuard(boss);
            }
            catch { /* 忽略 */ }
        }
    }

    /// <summary>兜底 ①：敌方侧回合开始**之前**（挂 `BeforeSideTurnStart` 的「第 N 回合」类）。</summary>
    [HarmonyPatch(typeof(Hook), nameof(Hook.BeforeSideTurnStart))]
    internal static class BeforeSideTurnStartPrefix
    {
        [HarmonyPrefix]
        private static void Prefix(ICombatState combatState, CombatSide side, IReadOnlyList<Creature> participants)
        {
            try
            {
                if (combatState == null || side != CombatSide.Enemy) return;
                foreach (var creature in combatState.Creatures)
                {
                    if (creature?.Monster is CharBossMonster boss) TryGuard(boss);
                }
            }
            catch { /* 忽略 */ }
        }
    }

    /// <summary>兜底 ②：敌方侧回合开始**之后**（挂 `AfterSideTurnStart` 的「第 N 回合」类）。</summary>
    [HarmonyPatch(typeof(Hook), nameof(Hook.AfterSideTurnStart))]
    internal static class AfterSideTurnStartPostfix
    {
        [HarmonyPostfix]
        private static void Postfix(ICombatState combatState, CombatSide side, IReadOnlyList<Creature> participants)
        {
            try
            {
                if (combatState == null || side != CombatSide.Enemy) return;
                foreach (var creature in combatState.Creatures)
                {
                    if (creature?.Monster is CharBossMonster boss) TryGuard(boss);
                }
            }
            catch { /* 忽略 */ }
        }
    }
}
