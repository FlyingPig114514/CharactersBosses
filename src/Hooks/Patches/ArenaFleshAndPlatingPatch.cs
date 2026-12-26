using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Powers;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Powers;
using MegaCrit.Sts2.Core.ValueProps;
using CharacterBosses.Core;

namespace CharacterBosses.Patches;

/// <summary>
/// **斗蛐蛐 #4 修正之二：血肉骨「血肉戏法」在竞技场里不生效**（用户 2026-12-09 实测）。
///
/// ==================== 根因（反编译 `SleightOfFleshPower.AfterPowerAmountChanged`） ====================
/// <code>
/// if (amount != 0 &amp;&amp; power.GetTypeForAmount(amount) == PowerType.Debuff
///     &amp;&amp; power.Owner.IsEnemy &amp;&amp; applier == sleightOfFleshPower.Owner
///     &amp;&amp; !(power is ITemporaryPower))
///     await CreatureCmd.Damage(ctx, power.Owner, Amount, Unpowered, sleightOfFleshPower.Owner);
/// </code>
/// 关键一条是 **`power.Owner.IsEnemy`** —— 它要求「被上负面效果的那位当时算**敌方**」。
/// 竞技场里**双方都是 `CombatSide.Enemy`**，所以对面那只（乐加维林族母）**不算敌方** ⇒
/// 条件永远不成立 ⇒ 血肉戏法一发伤害都不打（用户看到的「没有生效」）。
///
/// ==================== 修法 ====================
/// 竞技场里自己接管这一条：把「`IsEnemy`」换成「**异阵营**」（`ArenaCompat.IsCloneMonster`），
/// 其它条件（层数不为 0、是减益、施加者是她、不是临时 power）照旧。
/// 伤害公式/属性与反编译逐字一致：`CreatureCmd.Damage(ctx, 被施加者, Amount, Unpowered, 她)`。
/// </summary>
[HarmonyPatch(typeof(SleightOfFleshPower), nameof(SleightOfFleshPower.AfterPowerAmountChanged))]
internal static class ArenaSleightOfFleshPatch
{
    private static int _logs;

    [HarmonyPrefix]
    private static bool Prefix(SleightOfFleshPower __instance, PlayerChoiceContext choiceContext,
                               PowerModel power, decimal amount, Creature? applier, CardModel? cardSource,
                               ref Task __result)
    {
        try
        {
            if (!ArenaCompat.NoRealPlayers) return true;               // 正常对局：交给原版
            if (__instance?.Owner == null || power?.Owner == null || applier == null) return true;
            if (amount == 0m) return true;
            if (!ReferenceEquals(applier, __instance.Owner)) return true;          // 只有她自己上的才算
            if (power.GetTypeForAmount(amount) != PowerType.Debuff) return true;   // 只认减益
            if (power is ITemporaryPower) return true;                             // 原版也排除临时 power

            var victim = power.Owner;
            bool opposing;
            try
            {
                opposing = ArenaCompat.IsCloneMonster(victim) != ArenaCompat.IsCloneMonster(__instance.Owner);
            }
            catch { opposing = false; }
            if (!opposing) return true;

            decimal dmg = 0m;
            try { dmg = (decimal)__instance.Amount; } catch { dmg = 0m; }
            if (dmg <= 0m) return true;

            if (_logs++ < 30)
            {
                Logger.Log($"[CharBoss] 血肉戏法（竞技场）：{__instance.Owner.Name} 给对面的 {victim.Name} 上了" +
                           $"「{SafeEntry(power)}」⇒ 追加 {dmg} 点伤害" +
                           "（原版判 `power.Owner.IsEnemy`，竞技场里对面不算敌方 ⇒ 以前一发都不打）");
            }
            __result = Hit(__instance.Owner, victim, dmg);
            return false;
        }
        catch (Exception e)
        {
            if (_logs++ < 30) Logger.Log("[CharBoss] 血肉戏法（竞技场）判定失败（交给原版）: " + e.Message);
            return true;
        }
    }

    private static async Task Hit(Creature owner, Creature victim, decimal amount)
    {
        try
        {
            var ctx = new ThrowingPlayerChoiceContext();
            await CreatureCmd.Damage(ctx, victim, amount, ValueProp.Unpowered, owner);
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 血肉戏法追加伤害失败（忽略）: " + e.Message);
        }
    }

    private static string SafeEntry(PowerModel? p)
    {
        try { return p?.Id?.Entry ?? "?"; } catch { return "?"; }
    }
}

/// <summary>
/// **覆甲（`PlatingPower`）在竞技场里的发放时机**（用户 2026-12-09：「乐加维林族母的覆甲给予她格挡的时机似乎不对」）。
///
/// · 前缀拦掉原版「这一方回合结束时发格挡」（竞技场里那一方 = 双方，发完马上就被下一次回合开始清掉，
///   永远挡不到任何攻击）—— 详见 `Core/ArenaPlating` 的类注释；
/// · 改成**对面阵营开始行动时**补一次：`MonsterModel.PerformMove` 前缀（原版怪行动）
///   + `CharBossMonster.PrepareTurn` 里显式调用（我们的 Boss 行动，见 `CharBossMonster.Turn.cs`）。
/// </summary>
[HarmonyPatch(typeof(PlatingPower), nameof(PlatingPower.BeforeSideTurnEndEarly))]
internal static class ArenaPlatingTimingPatch
{
    private static int _logs;

    [HarmonyPrefix]
    private static bool Prefix(PlatingPower __instance, ref Task __result)
    {
        try
        {
            if (!ArenaCompat.NoRealPlayers) return true;       // 正常对局：原版
            if (__instance?.Owner?.Monster == null) return true;   // 只管怪物（玩家侧的覆甲照旧）

            // ★ v0.2.1664：拦掉原版**必须**回一个已完成的 Task。
            //   这个钩子由 `Hook.BeforeSideTurnEnd` 派发，原版把返回值交给
            //   `HookPlayerChoiceContext.AssignTaskAndWaitForPauseOrCompletion(task)` → `TaskHelper.WhenAny(task, …)`；
            //   留 null 就抛 `ArgumentNullException: Value cannot be null. (Parameter 'task1')`，
            //   把整条回合循环打死 ⇒ 斗蛐蛐第一回合双方都永远不动（用户 2026-12-26 实测：
            //   乐加维林族母 vs 血肉骨，日志里正好停在「覆甲（竞技场）：跳过 乐加维林族母…」那一行）。
            __result = Task.CompletedTask;

            if (_logs++ < 10)
            {
                Logger.Log($"[CharBoss] 覆甲（竞技场）：跳过 {__instance.Owner.Name} 的「回合结束发格挡」" +
                           "（竞技场里双方同阵营，那笔格挡会在下一次回合开始就被清掉 ⇒ 改在对面行动前补）");
            }
            return false;                                      // 不发
        }
        catch { return true; }
    }
}

/// <summary>原版怪行动前，给**对面**那只覆甲怪补格挡（见 <see cref="ArenaPlating"/>）。</summary>
[HarmonyPatch(typeof(MonsterModel), nameof(MonsterModel.PerformMove))]
internal static class ArenaPlatingBeforeMovePatch
{
    [HarmonyPrefix]
    private static void Prefix(MonsterModel __instance)
    {
        try
        {
            if (__instance == null) return;
            if (__instance is Monsters.CharBossMonster) return;      // 我们的 Boss 在 PrepareTurn 里自己调
            if (!ArenaCompat.NoRealPlayers) return;
            ArenaPlating.TopUpOpposing(__instance.Creature);
        }
        catch { /* 纯格挡，失败不影响行动 */ }
    }
}
