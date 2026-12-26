using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading.Tasks;
using HarmonyLib;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Cards;
using CharacterBosses.Monsters;

namespace CharacterBosses.Patches;

/// <summary>
/// ★★★ v0.2.1662（用户 2026-12-26：「为什么恐惧模式下愤怒战的坚毅未升级？（应当在进阶8升级）
///   即使其不升级，也应该烧指定的牌，而不会把要出的牌烧掉」）：
/// **未升级的「坚毅」（`TrueGrit`）在我们 Boss 手里也必须烧剧本点名的那张牌。**
///
/// ## 反编译（0.115）`TrueGrit.OnPlay`
/// ```csharp
/// await CreatureCmd.GainBlock(Owner.Creature, DynamicVars.Block, cardPlay);
/// if (IsUpgraded) {   // 升级版：从手牌挑 1 张（走 CardSelectCmd.FromHand + ExhaustSelectionPrompt）
///     var c = (await CardSelectCmd.FromHand(...)).FirstOrDefault(); if (c != null) await CardCmd.Exhaust(ctx, c);
///     return;
/// }
/// var hand = PileType.Hand.GetPile(Owner);
/// var random = Owner.RunState.Rng.CombatCardSelection.NextItem(hand.Cards);   // ← 未升级：**随机**一张
/// if (random != null) await CardCmd.Exhaust(ctx, random);
/// ```
/// 升级版走选牌 → `Core.BossCardSelector` 会按剧本 `Burned` 点名挑（正确）；
/// 而**未升级版是随机挑**，根本不经过选牌提示 ⇒ 剧本点名的那张（`Burn&lt;…&gt;()`）没被用到，
/// 反而可能把**她这一手正要打出去的牌**烧掉（用户实测）。
///
/// ## 本补丁
/// 只对**我们自己的角色 Boss**（`CharBossMonster`）、只在**未升级**这一支接管：
///   ① 格挡照给（和原版同一句 `CreatureCmd.GainBlock`）；
///   ② 烧牌：按剧本这一回合 `Burned = true` 点名的牌去手牌里找（找不到就退回原版那次随机挑，
///      保证「一定烧一张」，且两端跑的是同一条路 ⇒ 不会有随机数分歧）。
/// ⚠ 升级版、真人玩家的坚毅一律走原版。
/// </summary>
[HarmonyPatch]
internal static class TrueGritBurnsDesignatedCardPatch
{
    private static int _logs;

    private static MethodBase? TargetMethod()
        => AccessTools.Method(typeof(TrueGrit), "OnPlay",
                               new[] { typeof(PlayerChoiceContext), typeof(CardPlay) });

    [HarmonyPrepare]
    public static bool Prepare() => TargetMethod() != null;

    [HarmonyPrefix]
    public static bool Prefix(TrueGrit __instance, PlayerChoiceContext choiceContext, CardPlay cardPlay,
                              ref Task __result)
    {
        try
        {
            if (__instance == null) return true;
            if (__instance.IsUpgraded) return true;                                  // 升级版：原版选牌（已被我们接管）
            if (__instance.Owner?.Creature?.Monster is not CharBossMonster boss) return true;   // 只认我们的 Boss
            __result = PlayAsync(__instance, choiceContext, cardPlay, boss);
            return false;
        }
        catch { return true; }
    }

    private static async Task PlayAsync(TrueGrit card, PlayerChoiceContext ctx, CardPlay cardPlay,
                                       CharBossMonster boss)
    {
        try
        {
            await CreatureCmd.GainBlock(card.Owner.Creature, card.DynamicVars.Block, cardPlay);
        }
        catch { /* 格挡失败也别影响烧牌 */ }

        try
        {
            var hand = card.Owner?.PlayerCombatState?.Hand?.Cards;
            if (hand == null || hand.Count == 0) return;

            CardModel? pick = PickDesignatedBurned(boss, hand);
            string why = "剧本点名（Burned）";
            if (pick == null)
            {
                // 剧本没点名到 ⇒ 退回原版那次随机挑（两端同一条路，随机数消耗一致）
                try { pick = card.Owner.RunState?.Rng?.CombatCardSelection?.NextItem(hand); }
                catch { pick = null; }
                why = "剧本没点名到 ⇒ 退回原版随机";
            }
            if (pick == null) return;

            await CardCmd.Exhaust(ctx, pick);
            if (_logs++ < 16)
            {
                string entry = "?";
                try { entry = pick.Id?.Entry ?? "?"; } catch { /* 忽略 */ }
                Logger.Log($"[CharBoss] 坚毅（未升级）：烧牌 = {entry}（{why}）" +
                           "（原版未升级是随机烧一张，会把这一手要打的牌烧掉）");
            }
        }
        catch (Exception e)
        {
            try { Logger.Log("[CharBoss] 坚毅（未升级）烧牌失败: " + e.Message); } catch { /* 忽略 */ }
        }
    }

    /// <summary>剧本这一回合点名 `Burned = true` 的那张牌（按类型在手里找；找不到返回 null）。</summary>
    private static CardModel? PickDesignatedBurned(CharBossMonster boss, IReadOnlyList<CardModel> hand)
    {
        try
        {
            var script = boss.Def?.ScriptForAct(boss.ActIndex);
            int turn = boss.TurnNumber;
            for (int t = turn; t <= turn + 1; t++)      // 手套/抬手这种「回合号差一」的情形也扫一下
            {
                var scriptTurn = script?.TurnAt(t);
                if (scriptTurn?.Cards == null) continue;
                foreach (var entry in scriptTurn.Cards)
                {
                    if (entry?.Card == null || !entry.Burned) continue;
                    for (int i = 0; i < hand.Count; i++)
                    {
                        var c = hand[i];
                        if (c == null) continue;
                        if (c.GetType() != entry.Card) continue;
                        return c;
                    }
                }
            }
        }
        catch { /* 忽略 */ }
        return null;
    }
}
