using System;
using System.Threading.Tasks;
using HarmonyLib;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models.Cards;
using MegaCrit.Sts2.Core.Models.Powers;
using CharacterBosses.Core;
using CharacterBosses.Monsters;

namespace CharacterBosses.Patches;

/// <summary>
/// 三层 3 号「**添柴战**」（`IRONCLAD_EMBER`）的「**疯狂科学**」（<c>MadScience</c>）——
/// **好奇（Curious）只给 1 层，永不叠加**。
///
/// ## 原版行为（反编译 `.refs\sts2_111.dll` / `sts2_113.dll`，两版一致）
/// ```
/// MadScience.OnPlay(PlayerChoiceContext, CardPlay)        // async
///   switch (TinkerTimeType) { Attack…; Skill…; Power => ExecutePower(); default => throw }
/// ExecutePower:
///   case RiderEffect.Curious:
///       await PowerCmd.Apply<CuriousPower>(ctx, Owner.Creature,
///                                          DynamicVars["CuriousReduction"].BaseValue /* = 1 */,
///                                          Owner.Creature, this);
/// CuriousPower:
///   StackType => PowerStackType.Counter          // ⇐ 每打一次就 +1！
///   TryModifyEnergyCostInCombat: modifiedCost = originalCost - Amount;  return true;
/// ```
/// ⇒ 原版**会叠加**：她连打两张疯狂科学，好奇就是 2 层，能力牌费用 -2，
///   壁垒+ / 无惧疼痛+ / 腐化+ 这些会被直接减成 0 费。用户 2026-11-30 明确要求：
///   「注意别和原版重复计算，别给壁垒+减成 0 费」。
///
/// ## 我们的做法
/// 只对她**自己是 Power 型**的那张疯狂科学接管结算（第一个判据不满足就原样走原版）：
/// * 她身上**还没有**好奇 ⇒ 给 1 层；
/// * 她身上**已有**好奇（≥1）⇒ 什么都不做，保持 1 层。
///
/// 费用减少本身**完全交给原版** <see cref="CuriousPower.TryModifyEnergyCostInCombat"/> 实现，
/// 我们一行都不碰，所以「好奇 1 层 ⇒ 能力牌费用 -1」与原版完全一致，不存在重复计算。
///
/// 真人玩家在补丁工坊事件（TinkerTime）里拿到自己的疯狂科学，Owner 不是 Boss ⇒ 完全不接管。
/// </summary>
[HarmonyPatch(typeof(MadScience), "OnPlay", new[] { typeof(PlayerChoiceContext), typeof(CardPlay) })]
public static class EmberMadSciencePatch
{
    [HarmonyPrefix]
    public static bool Prefix(MadScience __instance, PlayerChoiceContext choiceContext, CardPlay cardPlay,
                              ref Task __result)
    {
        try
        {
            if (__instance == null) return true;
            // 只接管我们自己的添柴战 Boss（真人玩家 / 其它怪 / 事件机那张走原版）
            if (__instance.Owner?.Creature?.Monster is not CharBossMonster boss) return true;
            if (!EmberIroncladScript.IsEmberMadScience(boss)) return true;

            // 只接管「能力型」那张（配置没落地时原样走原版，不要替她改行为）
            if (__instance.TinkerTimeType != CardType.Power)
            {
                Logger.Log($"[CharBoss] 添柴战·疯狂科学：这张不是 Power 型（{__instance.TinkerTimeType}），走原版");
                return true;
            }

            __result = TakeOver(boss, __instance, choiceContext);
            return false;
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 添柴战·疯狂科学接管失败（改走原版）: " + e.Message);
            return true;
        }
    }

    /// <summary>接管后的结算：好奇有且只有 1 层。</summary>
    private static async Task TakeOver(CharBossMonster boss, MadScience mad, PlayerChoiceContext ctx)
    {
        try
        {
            var creature = boss.Creature;
            if (creature == null) return;

            int have = 0;
            try { have = creature.GetPowerAmount<CuriousPower>(); }
            catch (Exception e) { Logger.Log("[CharBoss] 添柴战·疯狂科学：读好奇层数失败 " + e.Message); }

            if (have >= 1)
            {
                Logger.Log($"[CharBoss] 添柴战·疯狂科学：已有好奇 {have} 层，不叠加（保持 1 层）");
                return;
            }

            await PowerCmd.Apply<CuriousPower>(ctx, creature, 1m, creature, mad);
            Logger.Log("[CharBoss] 添柴战·疯狂科学：获得好奇 1 层（她的能力牌费用 -1，永不叠加到 2 层）");
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 添柴战·疯狂科学结算失败: " + e);
        }
    }
}
