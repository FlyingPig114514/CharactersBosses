using System;
using System.Threading.Tasks;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Powers;
using MegaCrit.Sts2.Core.ValueProps;
using CharacterBosses.Powers;

namespace CharacterBosses.Patches;

/// <summary>
/// 砂忍（`NINJA_SAND`）的负面池里会出现原版 **失衡**（`ImbalancedPower`）：
/// 反编译原版 `<c>ImbalancedPower.AfterDamageGiven</c>`：
/// <code>
/// if (dealer == Owner &amp;&amp; result.WasFullyBlocked)
/// {
///     Flash();
///     if (!(Owner.Monster is BowlbugRock rock)) await CreatureCmd.Stun(Owner);
///     else rock.IsOffBalance = true;
/// }
/// </code>
/// 原版那颗只给**怪物**用（甲虫岩石）。砂忍把它丢给**真人玩家**时，
/// `CreatureCmd.Stun(玩家)` 会把这个生物的回合跳过 —— 真人玩家的回合状态机没有人替它重启
/// ⇒ **整局卡死**（用户 2026-12-21：「目前玩家有失衡打没破防的攻击牌会直接卡住」）。
///
/// 用户口径：「**改为直接结束玩家当前回合。把它归到只在本回合生效的较为强大的 debuff 里。**」
/// ⇒ 这里给 `ImbalancedPower.AfterDamageGiven` 挂前缀：
///   · 只在**我们的砂忍场**（场上有 `SandSabiPower`）、且 `Owner` 是**真人玩家**、且
///     「打出的攻击被完全格挡」时接管；
///   · 接管方式 = 调 `CombatManager.SetReadyToEndTurn(player, false, null)`
///     （和玩家自己点「结束回合」/ `PlayerCmd.EndTurn` 同一条路，当前这张牌结算完就换边）；
///   · 原版 `CreatureCmd.Stun` 整条跳过（`__result = Task.CompletedTask` + 返回 false）。
/// 另外那颗 debuff 本身在 `SandSabiPower.ThisTurnOnly` 里，玩家这一回合结束就自动摘掉
/// ⇒ 实际就是「一次性」的强效果。
/// </summary>
[HarmonyPatch(typeof(ImbalancedPower), nameof(ImbalancedPower.AfterDamageGiven))]
public static class NinjaImbalancedPatch
{
    private static int _logs;

    [HarmonyPrefix]
    public static bool Prefix(ImbalancedPower __instance, Creature? dealer, DamageResult result, ref Task __result)
    {
        try
        {
            var owner = __instance?.Owner;
            if (owner == null || dealer == null || !ReferenceEquals(dealer, owner)) return true;   // 不是她自己在挨打
            if (result == null || !result.WasFullyBlocked) return true;                            // 没被完全格挡：原版什么都不做

            // ★ v0.2.1527（用户：「失衡是盛碗虫石自带的吧，你别乱改」）：
            //   闸门收紧成「**这一回合 sabi 真的给玩家发过这层失衡**」——
            //   原版 `BowlbugRock`（盛碗虫石）自己的失衡、其它模组给的失衡，一律 `return true` 走原版。
            SandSabiPower? sabi = null;
            try
            {
                var combat = owner.CombatState;
                if (combat != null)
                {
                    foreach (var c in combat.Creatures)
                    {
                        if (c == null) continue;
                        sabi = c.GetPower<SandSabiPower>();
                        if (sabi != null) break;
                    }
                }
            }
            catch { sabi = null; }
            if (sabi == null || !sabi.GrantedImbalanced) return true;

            // 只有「真人玩家」才有「结束我的回合」这回事；怪物（含我们的影子玩家）照原版眩晕
            Player? player = null;
            try { player = owner.Player; } catch { player = null; }
            if (player == null) return true;

            __result = Task.CompletedTask;      // 吞掉原版整条协程（包括 CreatureCmd.Stun）
            // 原版这里还会 `Flash()`（图标闪一下）—— 它是 protected，这里不调，纯观感。
            try
            {
                var mgr = CombatManager.Instance;
                if (mgr != null && !mgr.IsPlayerReadyToEndTurn(player))
                    mgr.SetReadyToEndTurn(player, false, null);
            }
            catch (Exception e)
            {
                Log("结束玩家回合失败: " + e.Message);
            }
            Log($"{owner.Name} 身上的失衡（{owner.GetPower<ImbalancedPower>()?.Amount ?? 0} 层）" +
                "：攻击被完全格挡 ⇒ 直接结束玩家当前回合（不再 Stun）");
            return false;
        }
        catch (Exception e)
        {
            Log("前缀异常，交回原版: " + e.Message);
            return true;
        }
    }

    private static void Log(string message)
    {
        try
        {
            if (_logs++ > 20) return;
            Logger.Log("[CharBoss] 砂忍 失衡：" + message);
        }
        catch { /* 忽略 */ }
    }
}
