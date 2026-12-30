using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using HarmonyLib;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Powers;
using CharacterBosses.Core;
using CharacterBosses.Monsters;

namespace CharacterBosses.Patches;

/// <summary>
/// ★★★ v0.2.1754（用户 2026-12-30：「火焰屏障buff消失过早」）：
/// **斗蛐蛐里右边（后手）那只 Boss 的「火焰屏障」不要在她自己这一轮末就掉。**
///
/// ## 反编译（0.115）`FlameBarrierPower.AfterSideTurnEnd`
/// <code>
/// if (Owner.Side != side) await PowerCmd.Remove(this);   // 「对面那一侧回合结束」⇒ 到期
/// </code>
/// 原版语义（玩家）：自己回合打出 → 敌方回合被打时反弹 → **敌方回合结束**才掉 ✓。
///
/// ## 斗蛐蛐里为什么右边那只提前掉
/// 两只斗士都在 `CombatSide.Enemy` ⇒ 对她来说「对面那一侧」是 `CombatSide.Player`（看客那一侧），
/// 而**看客的回合就夹在每一轮末尾**（敌方回合 → 玩家回合秒结束）：
///   · **左边（先手）**：她出手 → 对面（右边）打她（反弹生效）→ 敌方回合结束 → 玩家回合结束才掉 ✓ 正常；
///   · **右边（后手）**：她出手**就在敌方回合最末** → 紧接着玩家回合结束 ⇒ 立刻掉
///     ⇒ 对面（左边）下一轮打过来时屏障早就没了（日志 19:56：巨石战在右，19:56:22 打出
///     `FLAME_BARRIER_POWER`，19:56:23 敌方回合结束 → 19:56:24 玩家回合开始，屏障当场消失）。
///
/// ## 修法
/// 施加时记账：**只有「右边（后手）」那只**（`SideOf == 1`）的 `FlameBarrierPower` 记进 `DeferOnce`；
/// `FlameBarrierPower.AfterSideTurnEnd` 前缀里第一次到期尝试**跳过**（不 `Remove`），第二次照原版掉
/// ⇒ 屏障会撑过对面那一轮的攻击（与玩家一致）。左边（先手）不记账 ⇒ 行为不变；
/// 正常对局 / 斗兽场 / 玩家自己的火焰屏障一个字节都不改。
/// </summary>
[HarmonyPatch]
internal static class CricketRightDuelistFlameBarrierPatch
{
    /// <summary>「第一次到期先跳过」的火焰屏障（引用比较；跳过一次后移出）。</summary>
    private static readonly HashSet<PowerModel> DeferOnce = new(ReferenceEqualityComparer.Instance);

    private static int _logs;

    /// <summary>施加时判定：斗蛐蛐 + 主人是我们右边（后手）那只角色 Boss ⇒ 记一笔。</summary>
    [HarmonyPatch(typeof(PowerCmd), nameof(PowerCmd.Apply), new[]
    {
        typeof(PlayerChoiceContext), typeof(PowerModel), typeof(Creature), typeof(decimal),
        typeof(Creature), typeof(CardModel), typeof(bool),
    })]
    [HarmonyPostfix]
    private static void ApplyPostfix(PowerModel power, Creature target)
    {
        try
        {
            if (power is not FlameBarrierPower) return;
            if (!CricketDuelCompat.ActiveNow) return;

            var boss = BossOfCreature(target);
            if (boss == null) return;
            if (CricketDuelCompat.SideOf(boss.Creature) != 1) return;      // 只改右边（后手）

            if (DeferOnce.Add(power) && _logs++ < 12)
            {
                Logger.Log($"[CharBoss] 斗蛐蛐火焰屏障：{boss.Creature?.Name} 在**右边（后手）** ⇒ 这一次到期先跳过" +
                           "（她的回合就在敌方回合最末，紧接着玩家回合结束就掉 ⇒ 对面还没打过来屏障就没了）");
            }
        }
        catch { /* 忽略 */ }
    }

    /// <summary>到期那一下：记过账的跳过第一次（其余交原版）。</summary>
    [HarmonyPatch(typeof(FlameBarrierPower), nameof(FlameBarrierPower.AfterSideTurnEnd))]
    [HarmonyPrefix]
    private static bool AfterSideTurnEndPrefix(FlameBarrierPower __instance, ref Task __result)
    {
        try
        {
            if (__instance == null) return true;
            if (!CricketDuelCompat.ActiveNow) return true;
            if (!DeferOnce.Remove(__instance)) return true;                // 没记账 / 第二次 ⇒ 照原版掉

            __result = Task.CompletedTask;
            if (_logs++ < 12)
            {
                string who = "?";
                try { who = __instance.Owner?.Name ?? "?"; } catch { /* 忽略 */ }
                Logger.Log($"[CharBoss] 斗蛐蛐火焰屏障：{who}（右边后手）这一次不清 ⇒ 撑过对面这一轮的攻击，" +
                           "下一轮末尾再按原版掉");
            }
            return false;
        }
        catch { return true; }
    }

    /// <summary>这个生物是某只我们角色 Boss 的（怪物生物或它的影子生物）。</summary>
    private static CharBossMonster? BossOfCreature(Creature? creature)
    {
        try
        {
            if (creature == null) return null;
            if (creature.Monster is CharBossMonster direct) return direct;
            var combat = creature.CombatState;
            if (combat == null) return null;
            foreach (var c in combat.Creatures)
            {
                if (c?.Monster is not CharBossMonster boss) continue;
                try
                {
                    if (ReferenceEquals(c, creature)) return boss;
                    if (ReferenceEquals(boss.Shadow?.Creature, creature)) return boss;
                }
                catch { /* 忽略 */ }
            }
        }
        catch { /* 忽略 */ }
        return null;
    }
}
