using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading.Tasks;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Monsters;
using MegaCrit.Sts2.Core.Models.Powers;
using MegaCrit.Sts2.Core.ValueProps;
using CharacterBosses.Core;
using CharacterBosses.Monsters;

namespace CharacterBosses.Patches;

/// <summary>
/// 「群起攻之」双尾鼠的**行动时机**：所有玩家回合结束后、所有敌方回合开始前。
/// 挂 `CombatManager.AfterAllPlayersReadyToEndTurn`（= 玩家们全点了结束回合之后、敌方回合开始之前）的**后缀**，
/// 逐只 `await rat.TakeTurn()`（原版 `TwoTailedRat` 自己那套 AI：抓 / 咬 / 尖啸 / 呼唤同伴）。
/// 只在本模组 <see cref="CharBossMonster"/> 的战斗里、且场上真有双尾鼠时才动手（其它战斗零开销）。
/// </summary>
[HarmonyPatch(typeof(CombatManager), "AfterAllPlayersReadyToEndTurn")]
public static class BossRatPackTurnPatch
{
    [HarmonyPostfix]
    public static void Postfix(CombatManager __instance)
    {
        try
        {
            if (__instance == null) return;
            // 异步驱动，异常只写日志（绝不打断回合流程）
            _ = BossRats.DriveAsync(__instance.DebugOnlyGetState());
        }
        catch (Exception e) { Logger.Log("[CharBoss] 群起攻之：驱动双尾鼠异常（忽略）: " + e.Message); }
    }
}

/// <summary>
/// **承伤优先级**：瓦皮 ＞ 双尾鼠 ＞ 奥斯提（用户 2026-12-21 原话）。
///
/// 原版链路（反编译 `Hook.ModifyUnblockedDamageTarget`）：把 current target 依次喂给每个
/// `ModifyUnblockedDamageTarget` 监听者，而 `DieForYouPower` 只在
/// 「`target == Owner.PetOwner?.Creature`」时把目标换成**它自己** ⇒ 谁先被轮到就谁顶。
/// ⇒ 我们在这里先自己算一遍：有双尾鼠可顶（且没有瓦皮）时直接返回双尾鼠，跳过原版那条链。
/// 没双尾鼠 / 有瓦皮 / 不是攻击伤害 ⇒ `return true`，原版链路一个字节都不动。
/// </summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.ModifyUnblockedDamageTarget))]
public static class BossRatPackPriorityPatch
{
    [HarmonyPrefix]
    public static bool Prefix(Creature originalTarget, ValueProp props, ref Creature __result)
    {
        try
        {
            var rat = BossRats.PickRatFor(originalTarget, props);
            if (rat == null) return true;
            __result = rat;
            return false;
        }
        catch { return true; }
    }
}

/// <summary>
/// 双尾鼠的「**呼唤同伴**」也要变成**玩家的宠物**（用户：会召唤新的同伴，它们也会成为你的宠物）。
///
/// 反编译原版 `TwoTailedRat.CallForBackup`：`await CreatureCmd.Add&lt;TwoTailedRat&gt;(CombatState, nextSlot)`
/// —— 那是**加进敌方**的。这里在 `CreatureCmd.Add(Creature)` 的**后缀**里补一刀：
/// 黑球机在场 + 方案还没转阵营时，把刚加进来的双尾鼠**翻成玩家宠物**
/// （`PetOwner` / `_pets` / 侧别 / 名册 全部搬过去，并补「为你而死」）。
/// </summary>
[HarmonyPatch]
public static class BossRatSummonPatch
{
    internal static MethodBase? TargetMethod()
        => AccessTools.Method(typeof(CreatureCmd), nameof(CreatureCmd.Add), new[] { typeof(Creature) });

    [HarmonyPrepare]
    public static bool Prepare() => TargetMethod() != null;

    [HarmonyPostfix]
    public static void Postfix(Creature? creature, ref Task __result)
    {
        try
        {
            if (creature == null) return;
            if (creature.Monster is not TwoTailedRat) return;
            if (__result == null) return;
            if (!BossRats.NeedPetConversion(creature)) return;
            __result = WrapAsync(__result, creature);
        }
        catch (Exception e) { Logger.Log("[CharBoss] 群起攻之：同伴转宠物补丁异常（忽略）: " + e.Message); }
    }

    private static async Task WrapAsync(Task inner, Creature rat)
    {
        try { await inner; } catch { /* 原版自己报 */ }
        try { await BossRats.ConvertNewRatToPetAsync(rat); }
        catch (Exception e) { Logger.Log("[CharBoss] 群起攻之：把新同伴翻成宠物失败: " + e.Message); }
    }
}
