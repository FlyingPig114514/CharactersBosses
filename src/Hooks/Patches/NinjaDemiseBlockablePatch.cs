using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models.Powers;
using MegaCrit.Sts2.Core.ValueProps;
using CharacterBosses.Powers;

namespace CharacterBosses.Patches;

/// <summary>
/// 砂忍（`NINJA_SAND`）特殊效果第 5 条（v0.2.1528，用户 2026-12-21 原话）：
/// 「在他特殊效果中毒那一部分下面再加一条：**消亡的伤害可以被格挡抵消**」。
///
/// 反编译原版（0.111 / 0.113 / 0.115 三份 DLL 完全一致）：
/// <code>
/// public sealed class DemisePower : PowerModel            // 消亡
/// {
///     public override async Task AfterSideTurnEnd(PlayerChoiceContext choiceContext, CombatSide side,
///                                                 IEnumerable&lt;Creature&gt; participants)
///     {
///         if (participants.Contains(base.Owner))
///             await CreatureCmd.Damage(choiceContext, base.Owner, base.Amount,
///                                      ValueProp.Unblockable | ValueProp.Unpowered, null, null);
///     }
/// }
/// </code>
/// 那笔伤害带着 **`Unblockable`** ⇒ 格挡一点不吸收。这里只把它**摘掉 `Unblockable`**
/// （保留 `Unpowered`：力量/易伤照样不参与，数值还是层数）⇒ 伤害改由格挡先吃。
///
/// 闸门（和「中毒可格挡」同一条口径，见 `PoisonStrikePower.Applies`）：
///   · 只在**砂忍在场**（场上有 `SandSabiPower`）时接管；
///   · 只对**玩家自己**（`Owner.Player != null`）身上的消亡接管；
///   其它任何战斗（原版消亡、别的 Boss、别的模组）**一个字节都不动**，仍走原版不可格挡那条。
///
/// 用 `TargetMethod()`（而不是 `[HarmonyPatch(typeof(...), "方法名")]`）是为了版本兼容：
/// 万一某个版本里 `DemisePower.AfterSideTurnEnd` 没了/改名了，Harmony 只是不挂，不会抛。
/// </summary>
[HarmonyPatch]
public static class NinjaDemiseBlockablePatch
{
    private static int _logs;

    internal static MethodBase? TargetMethod()
        => Core.GameCompat.DeclaredMethod(typeof(DemisePower), "AfterSideTurnEnd");

    /// <summary>消亡结算入口的前缀：砂忍场里「玩家身上的消亡」改成**可被格挡**。</summary>
    [HarmonyPrefix]
    public static bool Prefix(DemisePower __instance, PlayerChoiceContext choiceContext, CombatSide side,
                              IEnumerable<Creature> participants, ref Task __result)
    {
        try
        {
            var owner = __instance?.Owner;
            if (owner == null || participants == null) return true;
            if (!participants.Contains(owner)) return true;            // 原版这一步本来什么都不做
            if (owner.Player == null) return true;                     // 只对玩家生效
            if (!SandSabiPower.AnyIn(owner.CombatState)) return true;   // 砂忍不在场 ⇒ 原版

            __result = BlockableAsync(__instance!, choiceContext);
            return false;
        }
        catch (Exception e)
        {
            Log("前缀异常，交回原版: " + e.Message);
            return true;
        }
    }

    /// <summary>
    /// 和原版逐句对应，只把伤害属性从 `Unblockable | Unpowered` 换成 `Unpowered`。
    /// （原版那两句 `Flash();` 是 protected，这里不调，纯观感。）
    /// </summary>
    private static async Task BlockableAsync(DemisePower power, PlayerChoiceContext ctx)
    {
        try
        {
            var owner = power.Owner;
            if (owner == null) return;
            int amount = (int)Math.Round((double)power.Amount);
            if (amount <= 0) return;
            var results = await CreatureCmd.Damage(ctx, owner, power.Amount, ValueProp.Unpowered, null, null);
            int blocked = 0, lost = 0;
            try
            {
                foreach (var r in results)
                {
                    blocked += r.BlockedDamage;
                    lost += r.UnblockedDamage;
                }
            }
            catch { /* 纯日志 */ }
            Log($"消亡结算（可格挡）：{owner.Name} 消亡 {amount} 层 ⇒ 格挡吃掉 {blocked} 点、实际掉血 {lost} 点");
        }
        catch (Exception e)
        {
            Log("可格挡消亡结算失败: " + e.Message);
        }
    }

    private static void Log(string message)
    {
        try
        {
            if (_logs++ > 30) return;
            Logger.Log("[CharBoss] 砂忍 消亡：" + message);
        }
        catch { /* 忽略 */ }
    }
}
