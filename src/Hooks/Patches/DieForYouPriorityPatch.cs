using System;
using System.Collections.Generic;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Models.Powers;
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
        }
        catch { /* 忽略：出错就按原版 */ }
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
