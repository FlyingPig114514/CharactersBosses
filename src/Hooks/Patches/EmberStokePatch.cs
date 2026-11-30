using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using HarmonyLib;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Cards;
using CharacterBosses.Core;
using CharacterBosses.Monsters;

namespace CharacterBosses.Patches;

/// <summary>
/// 三层 3 号「**添柴战**」（`IRONCLAD_EMBER`）的「**添柴**」（<c>Stoke</c>）**由我们接管生成了什么**。
///
/// ## 原版行为（反编译 `.refs\sts2_111.dll` / `sts2_113.dll` 的 `Stoke.OnPlay`，两版一致）
/// <code>
/// exhaustCount = 手牌张数；
/// foreach (手牌) await CardCmd.Exhaust(choiceContext, card);                        // ① 消耗**整只手牌**
/// cards = CardFactory.GetForCombat(owner, 角色卡池, exhaustCount, Rng.CombatCardGeneration); // ② 随机取同样张数
/// if (IsUpgraded) CardCmd.Upgrade(cards, CardPreviewStyle.None);                   // ③ 升级（添柴+）
/// await CardPileCmd.AddGeneratedCardsToCombat(cards, PileType.Hand, owner);         // ④ 进手牌
/// </code>
///
/// ## 用户设计要的是（`docs/plans/boss-ironclad-ember.md` §1，逐字）
/// > 2. 添柴+（消耗 2 张打击。**壁垒+和岿然不动+是添柴印出来的**，所以不在卡组里也不会被这张添柴+给消耗）
/// > 6. 灰烬打击、添柴（消耗打击和全身撞击，**印出 2 张欺凌**）
///
/// 两处都对不上 ①/②：原版会把**整只手牌**都烧掉（连壁垒+/岿然不动+ 一起），而且印什么是随机的。
/// ⇒ 这里**整个接管** `OnPlay`：
///   · **消耗**：不在这里做 —— 剧本已经用 `ScriptCard.ExhaustWith` 点名单，
///     并且那条名单**本来就有统一管线**（`CharBossMonster.PlayOne` 打完这张牌后调 `Core.BossPurify.Handle`，
///     逐张 `CardCmd.Exhaust` 并带烧牌特效）。**再烧一次就是双份**（这一点是任务里特意提醒的）。
///   · **印牌**：按 `ScriptCard.PrintsUpgradedToHand` 的顺序，每项一张，直接进**她的手牌**
///     （`ICombatState.CreateCard` + `CardPileCmd.AddGeneratedCardsToCombat(..., PileType.Hand, owner)`）。
///   · `return false` ⇒ 原版那一整段（含随机印牌）不执行。
///
/// ⚠ **升级状态跟着这张添柴自己走**（不是无条件升级）：
///   第 2 回合的「添柴**+**」⇒ 印出「壁垒+ / 岿然不动+」；
///   第 6 回合的「添柴」（未升级）⇒ 印出「欺凌 ×2」（设计稿写的正是没升级的欺凌）。
///   这正好等于原版 ③ 的语义（`if (IsUpgraded) Upgrade(cards)`），只是把「随机取」换成了「点名」。
///
/// ⚠ **手上已经有同名牌时复用那一张、绝不再造第二张**：剧本（`From = "ai"` 的条目）已经把
///   「添柴印出来的那几张」摆在她手里了（意图也是照它显示的，和 `BossScriptTakeQueue` 处理
///   机关盒/君权自授那套约定一样）。再造一张就变成「手上 1 张 + 印出来 1 张」两张不同的牌。
///
/// 真人玩家打「添柴」时完全不受影响（第一个判据就 return true 走原版）。
/// </summary>
[HarmonyPatch(typeof(Stoke), "OnPlay", new[] { typeof(PlayerChoiceContext), typeof(CardPlay) })]
public static class EmberStokePatch
{
    [HarmonyPrefix]
    public static bool Prefix(Stoke __instance, PlayerChoiceContext choiceContext, CardPlay cardPlay,
                              ref Task __result)
    {
        try
        {
            if (__instance == null) return true;
            // 只接管我们自己的 Boss（真人玩家 / 其它怪一律走原版）
            if (__instance.Owner?.Creature?.Monster is not CharBossMonster boss) return true;

            var entry = FindEntry(boss, __instance);
            if (entry == null || entry.PrintsUpgradedToHand == null || entry.PrintsUpgradedToHand.Length == 0)
            {
                // 剧本没点名要印什么 ⇒ 说明这场战斗不是添柴战（或这一手不接管）
                return true;
            }

            __result = TakeOver(boss, __instance, entry);
            return false;
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 添柴接管失败（改走原版随机印牌）: " + e.Message);
            return true;
        }
    }

    /// <summary>接管后的完整结算（只做「印牌」；「消耗」交给 `Core.BossPurify`）。</summary>
    private static async Task TakeOver(CharBossMonster boss, Stoke stoke, ScriptCard entry)
    {
        try
        {
            var owner = boss.Shadow;
            var combat = boss.CombatState;
            var pcs = owner?.PlayerCombatState;
            if (owner == null || combat == null || pcs == null) return;

            bool upgrade = false;
            try { upgrade = stoke.IsUpgraded; } catch { upgrade = false; }

            var taken = new List<CardModel>();
            var made = new List<CardModel>();

            foreach (var type in entry.PrintsUpgradedToHand)
            {
                if (type == null) continue;

                // ① 手上已经有这一张（剧本摆好的）⇒ 复用，不造第二张
                var existing = FindInHand(pcs, type, taken);
                if (existing != null)
                {
                    if (upgrade && !existing.IsUpgraded) existing.UpgradeInternal();
                    taken.Add(existing);
                    continue;
                }

                // ② 手上没有 ⇒ 真造一张（走原版同一条 CreateCard + AddGeneratedCardsToCombat）
                try
                {
                    var canonical = ModelDb.GetById<CardModel>(ModelDb.GetId(type));
                    if (canonical == null) { Logger.Log($"[CharBoss] 添柴印牌：取不到 {type.Name} 的 canonical"); continue; }
                    var card = combat.CreateCard(canonical, owner);
                    if (card == null) continue;
                    if (upgrade && !card.IsUpgraded) card.UpgradeInternal();
                    await CardPileCmd.AddGeneratedCardsToCombat(new[] { card }, PileType.Hand, owner);
                    taken.Add(card);
                    made.Add(card);
                }
                catch (Exception e)
                {
                    Logger.Log($"[CharBoss] 添柴印牌：造 {type.Name} 失败: {e.Message}");
                }
            }

            Logger.Log($"[CharBoss] 添柴（接管）：剧本点名印 {entry.PrintsUpgradedToHand.Length} 张" +
                       $"（{(upgrade ? "升级版，跟着这张添柴+" : "未升级，跟着这张添柴")}）" +
                       $"[{string.Join(",", Array.ConvertAll(entry.PrintsUpgradedToHand, t => t?.Name ?? "?"))}]" +
                       $"；新造 {made.Count} 张、复用手里已有的 {taken.Count - made.Count} 张" +
                       "；消耗名单由 BossPurify 统一处理（这里不再烧一次）");
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 添柴接管结算失败: " + e);
        }
    }

    /// <summary>这一回合的剧本里，哪一条对应她刚打出的这张「添柴」（按类型认，和 `BossPurify.FindEntry` 同一套）。</summary>
    private static ScriptCard? FindEntry(CharBossMonster boss, CardModel played)
    {
        try
        {
            var turn = boss.Def?.ScriptForAct(boss.ActIndex)?.TurnAt(boss.TurnNumber);
            if (turn?.Cards == null) return null;
            foreach (var entry in turn.Cards)
            {
                if (entry?.PrintsUpgradedToHand == null || entry.PrintsUpgradedToHand.Length == 0) continue;
                var type = MultiplayerCardSwap.Resolve(entry.Card, boss);
                if (type != null && played.GetType() == type) return entry;
            }
        }
        catch { /* 忽略 */ }
        return null;
    }

    /// <summary>手牌里同类型、且还没被这一手收走的那一张。</summary>
    private static CardModel? FindInHand(PlayerCombatState? pcs, Type type, List<CardModel> taken)
    {
        try
        {
            if (pcs == null) return null;
            foreach (var card in pcs.Hand.Cards)
            {
                if (card == null) continue;
                if (card.GetType() != type) continue;
                if (taken.Any(t => ReferenceEquals(t, card))) continue;
                return card;
            }
        }
        catch { /* 忽略 */ }
        return null;
    }
}
