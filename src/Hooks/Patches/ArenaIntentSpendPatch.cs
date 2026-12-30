using System;
using System.Threading.Tasks;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Models;
using CharacterBosses.Core;
using CharacterBosses.Monsters;
using CharacterBosses.Powers;

namespace CharacterBosses.Patches;

/// <summary>
/// ★★★ v0.2.1750（用户 2026-12-30：「我记得之前斗兽场做过根除骨的斗蛐蛐适配，现在这个模组好像没有？」）：
/// **竞技场里「对面是原版怪」时，把它的「意图费用」（<see cref="ArenaIntentCost"/>）当成它花的「能量」**。
///
/// 缺口（核查结论）：根除骨「预借时间」与刀猎「袖里乾坤」都是按**玩家出牌**计数的
/// （`AfterCardPlayed` / `BeforeCardPlayed`），而竞技场里对面是**原版怪**时：它没有手牌、
/// 也没有能量 ⇒ 那个计数永远是 0 ⇒ 两条特殊效果对原版怪对手等于白板
/// （日志实证 2026-12-30 19:08 根除骨 vs 腐化之心：整局一条「预借时间记账」都没有）。
/// 当时（2026-12-07）定的口径就是「用怪物意图的**费用**当它的花费」，
/// 纯函数 `ArenaIntentCost.Compute` 也写好了 —— 但**一个调用点都没有**（只有自检日志）。
///
/// 本文件把它接上：`MonsterModel.PerformMove` 后置（原版怪每打出一招）算这一招的费用，
/// 然后交给两只 Boss 各自结算：
/// <list type="bullet">
///   <item>根除骨（带 <see cref="BorrowedTimeBossPower"/>）→ `NoteArenaOpponentSpend`：
///     累计到门槛（正常 10 / 恐惧 6）就给它 1 层原版「预借时间」
///     （原版怪 ⇒ `ArenaBorrowedTimeAdaptPatch` 让它**眩晕一回合**）+ 根除骨 +1 能量；</item>
///   <item>刀猎（带 <see cref="SleeveTrickPower"/>）→ 「耗能 ≥ 2」改成「这一招的意图费用 ≥ 2」，
///     每回合首次触发就给她塞小刀（与玩家路径同一条：`CreateShivInHand` + 前置）。</item>
/// </list>
///
/// ⚠ 只在 `ArenaCompat.NoRealPlayers`（斗蛐蛐 / 斗兽场）里、只对**原版怪**的动作生效，且必须与那只
///   Boss **不同阵营**（`ArenaCompat.SameFaction`，斗蛐蛐按 duel side）⇒ 正常对局 / 打自己的召唤物一个字节都不改。
/// </summary>
[HarmonyPatch(typeof(MonsterModel), nameof(MonsterModel.PerformMove))]
internal static class ArenaIntentSpendPatch
{
    private static int _logs;

    [HarmonyPostfix]
    private static void Postfix(MonsterModel __instance)
    {
        try
        {
            if (__instance == null) return;
            if (__instance is CharBossMonster) return;                    // 我们自己的 Boss 走「数牌 / 花能量」那条
            if (!ArenaCompat.NoRealPlayers) return;                       // 只在竞技场

            var mover = __instance.Creature;
            if (mover == null || !mover.IsAlive || mover.IsDead) return;

            decimal cost = ArenaIntentCost.CostOfMove(__instance);
            if (cost <= 0m) return;                                       // 休眠 / 眩晕 / 没有意图 ⇒ 不算

            var combat = mover.CombatState;
            if (combat == null) return;

            foreach (var c in combat.Creatures)
            {
                if (c?.Monster is not CharBossMonster boss) continue;
                if (!c.IsAlive || c.IsDead) continue;
                bool same = false;
                try { same = ArenaCompat.SameFaction(mover, c); } catch { same = true; }
                if (same) continue;                                       // 只统计「对面那只」的动作

                // ① 根除骨：预借时间
                var bt = c.GetPower<BorrowedTimeBossPower>();
                if (bt != null)
                {
                    try { bt.NoteArenaOpponentSpend(mover, cost); }
                    catch (Exception e) { Log("[CharBoss] 预借时间（原版怪意图费用）记账失败: " + e.Message); }
                }

                // ② 刀猎：袖里乾坤
                var sleeve = c.GetPower<SleeveTrickPower>();
                if (sleeve != null && cost >= 2m)
                {
                    try { TaskHelper.RunSafely(sleeve.NoteArenaOpponentCostAsync(cost)); }
                    catch (Exception e) { Log("[CharBoss] 袖里乾坤（原版怪意图费用）触发失败: " + e.Message); }
                }
            }
        }
        catch (Exception e) { Log("[CharBoss] 竞技场意图费用结算异常（忽略）: " + e.Message); }
    }

    private static void Log(string message)
    {
        try
        {
            if (_logs++ > 30) return;
            Logger.Log(message);
        }
        catch { /* 忽略 */ }
    }
}
