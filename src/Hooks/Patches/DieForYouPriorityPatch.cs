using System;
using System.Collections.Generic;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Powers;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.ValueProps;
using CharacterBosses.Core;

namespace CharacterBosses.Patches;

/// <summary>
/// ★★★ v0.2.1769（用户 2026-12-31，群聊截图：`我以为是一只老鼠死了，下一只接着抗伤害` /
/// `结果那一只滴血的老鼠死了，伤害全到我身上了`；飞猪：「因为原版玩家不会同时有 2 个为你而死的随从」）：
///
/// **多个「为你而死」的随从同时在场时，按固定优先级承伤**：
/// <code>
/// 瓦皮 ＞ （格挡） ＞ 双尾鼠 ＞ 奥斯提 ＞ 其它拥有「为你而死」的宠物 ＞ 玩家
/// </code>
/// 原版（反编译 0.115 `DieForYouPower.ModifyUnblockedDamageTarget`）只看「这一个 power 的主人是不是
/// 被打那位玩家的宠物」，多个宠物各返回自己 ⇒ **谁最后说话谁赢**（节点顺序决定），并没有优先级，
/// 也不会在一只快死时换下一只。
///
/// 这一版做的事：在这个钩子上挂**后置**，从「同一主人名下、活着、带 `DieForYouPower`」的宠物里
/// 按上面那把尺子挑一只返回（不再让原版随便定）。
/// ⚠ 「一只死了/快死了 ⇒ 溢出转给下一只」那条**连锁**还没做（见 `docs/plans/dieforyou-priority.md`）。
/// </summary>
[HarmonyPatch(typeof(DieForYouPower), nameof(DieForYouPower.ModifyUnblockedDamageTarget))]
internal static class DieForYouPriorityPatch
{
    private static int _logs;

    /// <summary>★ v0.2.1770：这位主人名下**刚才**由谁承伤（用来把溢出交给「链上的下一只」）。</summary>
    private static readonly Dictionary<Creature, Creature> Absorber = new(ReferenceEqualityComparer.Instance);

    [HarmonyPostfix]
    private static void Postfix(Creature target, ref Creature __result)
    {
        try
        {
            if (__result == null) return;
            var owner = __result.PetOwner?.Creature;          // 宠物主人（被保护的玩家/影子玩家）
            if (owner == null) return;
            if (!ReferenceEquals(target, owner)) return;      // 只在「本来要打主人」时才接管

            var combat = owner.CombatState;
            if (combat == null) return;

            Creature? best = null;
            int bestRank = int.MaxValue;
            foreach (var c in combat.Creatures)
            {
                if (c == null || c.IsDead || !c.IsAlive) continue;
                try { if (c.GetPower<DieForYouPower>() == null) continue; } catch { continue; }
                if (!ReferenceEquals(c.PetOwner?.Creature, owner)) continue;   // 只管同一个主人名下的
                int rank = RankOf(c);
                if (rank < bestRank) { best = c; bestRank = rank; }
            }
            if (best == null || ReferenceEquals(best, __result)) return;

            if (_logs++ < 20)
            {
                string from = cname(__result), to = cname(best), who = cname(owner);
                Logger.Log($"[CharBoss] 为你而死·承伤优先级：{who} 挨的这一下改由 {to} 承担（原版会交给 {from}）" +
                           "（瓦皮＞格挡＞双尾鼠＞奥斯提＞其它为你而死的宠物＞玩家）");
            }
            __result = best;
            try { Absorber[owner] = best; } catch { /* 忽略 */ }
        }
        catch { /* 忽略：出错就按原版 */ }
    }

    /// <summary>
    /// ★★★ v0.2.1770：**连锁溢出** —— 一只宠物吃不下（会死）时，剩下的伤害交给「链上的下一只」，
    /// 而不是直接落到玩家身上（用户：`我以为是一只老鼠死了，下一只接着抗伤害`）。
    ///
    /// 挂点（反编译 0.115 `CreatureCmd.Damage` 的伤害流程）：
    /// <code>
    /// ① Hook.ModifyPreBlockDamageTarget → 瓦皮        ② 格挡
    /// ③ Hook.ModifyUnblockedDamageTarget → 为你而死的宠物（这一档由本类的后置按优先级挑）
    /// ④ 宠物吃不下 ⇒ overkill 交给 Hook.ModifyHpLost(target = 主人, phase = AfterOsty) ⇒ 玩家掉血
    /// </code>
    /// ④ 就是这里：目标是真人玩家（`Side == Player`）且主人名下还有**排在刚才那只之后**的活着的
    /// `DieForYouPower` 宠物 ⇒ 玩家这一笔记 0，把那笔溢出转给下一只（真伤害时才真打，预览同样记 0）。
    /// </summary>
    [HarmonyPatch(typeof(Hook), nameof(Hook.ModifyHpLost))]
    internal static class ChainOverflow
    {
        private static int _chainLogs;
        private static int _handingOver;

#if STS2_115
        [HarmonyPrefix]
        private static bool Prefix(ICombatState? combatState, Creature target, decimal amount, ValueProp props,
                                   Creature? dealer, CardModel? cardSource, DamagePreviewTiming timing,
                                   HpLossHookPhase phases, ref decimal __result)
#else
        [HarmonyPrefix]
        private static bool Prefix(ICombatState? combatState, Creature target, decimal amount, ValueProp props,
                                   Creature? dealer, CardModel? cardSource,
                                   HpLossHookPhase phases, ref decimal __result)
#endif
        {
            try
            {
                if (_handingOver != 0) return true;             // 我们自己转出去的那一笔不再接力
                if (phases != HpLossHookPhase.AfterOsty) return true;
                if (amount <= 0m) return true;
                if (target == null || target.Player == null) return true;
                try { if (target.Side != CombatSide.Player) return true; } catch { return true; }   // 只管真人玩家（不含我们的影子玩家）
                if (combatState == null) return true;

                // 刚才承伤的是谁（没有记录 = 这一击本来就没走「为你而死」）⇒ 不管
                if (!Absorber.TryGetValue(target, out var last) || last == null) return true;

                var next = NextInChain(combatState, target, last);
                if (next == null) { Absorber.Remove(target); return true; }   // 链上没有下一只 ⇒ 玩家自己挨

                __result = 0m;                                   // 玩家这一笔记 0
                bool real = true;
#if STS2_115
                real = timing == DamagePreviewTiming.None;
#else
                try { real = CharacterBosses.Powers.BossOstyUndyingPower.RealDamageGate.Inside; } catch { real = true; }
#endif
                Absorber[target] = next;                         // 下一只接着扛（再溢出就再往下传）
                if (real && System.Threading.Interlocked.CompareExchange(ref _handingOver, 1, 0) == 0)
                {
                    try
                    {
                        var ctx = new BlockingPlayerChoiceContext();
                        // Unpowered：不会再被「为你而死」转走（宠物不是主人）、也不会被倍率放大
                        var task = CreatureCmd.Damage(ctx, next, amount, ValueProp.Unpowered, dealer, cardSource, null);
                        _ = task.ContinueWith(t =>
                        {
                            _handingOver = 0;
                            var ex = t.Exception?.GetBaseException();
                            if (ex != null) Logger.Log("[CharBoss] 为你而死·连锁溢出异常: " + ex.Message);
                        }, System.Threading.Tasks.TaskContinuationOptions.ExecuteSynchronously);
                    }
                    catch (Exception e)
                    {
                        _handingOver = 0;
                        Logger.Log("[CharBoss] 为你而死·连锁溢出失败: " + e.Message);
                    }
                }
                if (_chainLogs++ < 30)
                {
                    Logger.Log($"[CharBoss] 为你而死·连锁溢出：玩家这一下还剩 {amount:0.##} 点，{cname(last)} 吃不下 ⇒ " +
                               $"按优先级改由 {cname(next)} 接着扛（链：瓦皮＞格挡＞双尾鼠＞奥斯提＞其它＞玩家）");
                }
                return false;                                    // 跳过原版（它会把溢出给玩家）
            }
            catch { return true; }
        }

        /// <summary>「链上排在 <paramref name="last"/> 之后」的下一只活着的为你而死宠物。</summary>
        private static Creature? NextInChain(ICombatState combat, Creature owner, Creature last)
        {
            try
            {
                var pets = new List<Creature>();
                foreach (var c in combat.Creatures)
                {
                    if (c == null || c.IsDead || !c.IsAlive) continue;
                    try { if (c.GetPower<DieForYouPower>() == null) continue; } catch { continue; }
                    if (!ReferenceEquals(c.PetOwner?.Creature, owner)) continue;
                    pets.Add(c);
                }
                if (pets.Count == 0) return null;
                pets.Sort((a, b) =>
                {
                    int r = RankOf(a).CompareTo(RankOf(b));
                    if (r != 0) return r;
                    return (a.CombatId ?? 0u).CompareTo(b.CombatId ?? 0u);
                });
                int idx = pets.FindIndex(p => ReferenceEquals(p, last));
                if (idx < 0) return pets[0];                     // 刚才那只已经不在列表里（死了）⇒ 从队首开始
                return idx + 1 < pets.Count ? pets[idx + 1] : null;
            }
            catch { return null; }
        }
    }

    /// <summary>承伤优先级：数值越小越优先。</summary>
    private static int RankOf(Creature c)
    {
        try
        {
            var m = c.Monster;
            if (m != null)
            {
                try { if (BossWuppy.IsBossWuppy(c)) return 1; } catch { /* 忽略 */ }
                if (m is MegaCrit.Sts2.Core.Models.Monsters.TwoTailedRat) return 2;   // 双尾鼠
                if (m is MegaCrit.Sts2.Core.Models.Monsters.Osty) return 3;           // 奥斯提
                string n = m.GetType().Name;
                if (n.IndexOf("Wuppy", StringComparison.OrdinalIgnoreCase) >= 0) return 1;
            }
        }
        catch { /* 忽略 */ }
        return 4;   // 其它拥有「为你而死」的宠物
    }

    private static string cname(Creature? c)
    {
        try
        {
            if (c == null) return "?";
            if (c.Monster != null) return c.Monster.Id.Entry;
            return c.Name ?? "?";
        }
        catch { return "?"; }
    }
}
