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

// ★ v0.2.1666：这里原来还有一个 `ArenaSleightOfFleshPatch`（竞技场里接管
//   `SleightOfFleshPower.AfterPowerAmountChanged` 补那 13 点伤害）。已删除 —— 它是**死代码**：
//   同一个方法上还挂着 `SleightOfFleshBossPatch`（v0.2.356），它对「持有者是我们 Boss」的每一次
//   派发都 `return false`（把原版那条压掉），所以本类一次都没执行过
//   （2026-12-26 实测日志：只有 `吞噬生命钩子：…`，从没有 `血肉戏法（竞技场）：…`）。
//   那 13 点现在统一由 `Powers/BossDevourLifePower`（吞噬生命，她必然带的那层特殊效果）结算，
//   它已按竞技场口径判「异阵营」。留在这里只会和它**抢着打第二次**。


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
