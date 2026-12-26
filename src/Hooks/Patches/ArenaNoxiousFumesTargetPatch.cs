using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models.Powers;
using CharacterBosses.Core;

namespace CharacterBosses.Patches;

/// <summary>
/// **斗蛐蛐 / 竞技场：毒雾（<c>NoxiousFumesPower</c>）只给对面那只上毒，不再连她自己一起毒**
/// （用户 2026-12-26：「毒雾怎么同时给它们2个上毒？」）。
///
/// ==================== 根因（反编译 `NoxiousFumesPower.AfterSideTurnStart`） ====================
/// <code>
/// if (!participants.Contains(base.Owner)) return;
/// … VFX …
/// await PowerCmd.Apply&lt;PoisonPower&gt;(new ThrowingPlayerChoiceContext(),
///                                     base.CombatState.HittableEnemies, base.Amount, base.Owner, null);
/// </code>
/// 它取的是 `CombatState.HittableEnemies` —— 「从**出手方**看过去的敌人」。
/// 竞技场里两只怪都在 `CombatSide.Enemy`，而 `ColosseumArenaTargetingPatch.HittableEnemiesPatch`
/// 只有**认得出出手方**（正在出牌 / 斗蛐蛐的 `CricketArena.IsPerforming`）时才把这份表换成「异阵营」；
/// 回合开始的那一刻两种都还没有（`IsPerforming` 只在某一招**正在结算**期间为真）
/// ⇒ 退回原版 `Enemies.Where(IsHittable)` = **两边都算敌人** ⇒ 毒雾把她自己也毒了
/// （日志实证：`PowerApply 诊断：POISON_POWER 2 → 涂毒猎（施加者=涂毒猎…）`
///  紧跟着 `涂毒诊断: dealer=涂毒猎 … 目标=涂毒猎` 的自我涂毒链）。
///
/// ==================== 修法 ====================
/// 只在竞技场（`ArenaCompat.NoRealPlayers`）里接管这一个钩子：目标换成
/// `ArenaCompat.ArenaOpponents(owner)`（斗蛐蛐按 duel side、斗兽场按克隆方），
/// 层数 / 施加者 / 时机与原版逐字一致。正常对局一个字节都不动。
/// </summary>
[HarmonyPatch(typeof(NoxiousFumesPower), nameof(NoxiousFumesPower.AfterSideTurnStart))]
internal static class ArenaNoxiousFumesTargetPatch
{
    private static int _logs;

    [HarmonyPrefix]
    private static bool Prefix(NoxiousFumesPower __instance, CombatSide side,
                               IReadOnlyList<Creature> participants, ICombatState combatState,
                               ref Task __result)
    {
        try
        {
            if (!ArenaCompat.NoRealPlayers) return true;              // 正常对局：原版

            var owner = __instance?.Owner;
            if (owner == null || participants == null || combatState == null) return true;

            bool participating = false;
            try { participating = System.Linq.Enumerable.Contains(participants, owner); }
            catch { participating = false; }
            if (!participating) { __result = Task.CompletedTask; return false; }   // 原版同样直接 return

            var targets = ArenaCompat.ArenaOpponents(owner);
            if (targets == null || targets.Count == 0) return true;    // 认不出对手 ⇒ 交回原版

            __result = ApplyAsync(__instance, owner, targets);
            return false;
        }
        catch { return true; }
    }

    private static async Task ApplyAsync(NoxiousFumesPower power, Creature owner, List<Creature> targets)
    {
        try
        {
            await Cmd.CustomScaledWait(0.2f, 0.4f);
            await PowerCmd.Apply<PoisonPower>(new ThrowingPlayerChoiceContext(), targets, power.Amount, owner, null);

            if (_logs++ < 20)
            {
                string names = "";
                foreach (var c in targets) names += (names.Length > 0 ? " | " : "") + (c?.Name ?? "?");
                Logger.Log($"[CharBoss] 毒雾（竞技场）：{owner.Name} 只给对面的 [{names}] 上 " +
                           $"{power.Amount} 层中毒（原版取 `HittableEnemies`，竞技场里回合开始那一刻" +
                           "认不出出手方 ⇒ 会把两边都算成敌人、连她自己一起毒）");
            }
        }
        catch (Exception e) { Logger.Log("[CharBoss] 毒雾（竞技场）结算失败: " + e.Message); }
    }
}
