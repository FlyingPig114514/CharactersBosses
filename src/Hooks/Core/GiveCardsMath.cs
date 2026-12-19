using System;
using MegaCrit.Sts2.Core.Models;
using CharacterBosses.Monsters;

namespace CharacterBosses.Core;

/// <summary>
/// ★★ v0.2.1483（用户 2026-12-19）：新意图「**这个敌人将会给你 X 张牌**」的判定
/// （`GiveCardsIntent`，见 `Core/GiveCardsIntent.cs`）。
///
/// 用户原话：
/// > 这个新意图是策略的一种，描述为：这个敌人将会给你 x 张牌。
/// > 意图图标把塞状态牌的策略的那个图标（是一个黑色的周围染上了紫色流动的火焰的卡牌）
/// > 周围的紫色火焰去掉，把卡牌变成白色，保留左下角的数字（代表着会塞几张牌）
/// 以及
/// > 怎么华丽猎和愤怒战也没有
///
/// 口径：**只有「塞给玩家的不是状态牌」才算给牌**（塞状态牌仍旧走紫灰的 `StatusIntent`，
/// 比如碎屑储的碎屑 —— 用户 2026-12-18 的 R10「碎屑储塞的碎屑确实是状态，还是用原来的」）。
/// 目前一共三处（都有实机 / 代码证据）：
/// <list type="number">
///   <item><b>华丽猎（`SILENT_GRAND_FINALE`）·华丽收场</b>：
///         `GrandFinaleSilentScript.GiveShivsAfterGrandFinaleAsync` ⇒ 3 张**小刀**进所有玩家的弃牌堆
///         （恐惧模式改成抽牌堆的随机位置，张数不变）。</item>
///   <item><b>愤怒战 · 愤怒</b>：特殊效果「群情激奋」（`Powers/IroncladRagePower`）
///         ⇒ 她打出「愤怒」时给**每位真人玩家**的弃牌堆塞 **1 张愤怒**。</item>
///   <item><b>嘉豪忍（`NINJA_JIAHAO`）· I SEE YOU</b>：她自己印出来的牌会在**同一时机**
///         给所有真人玩家各塞一张（`LexJiahaoMechanics.OnPrinted`，v0.2.1482）。
///         目前她会印的牌：佛和神呐（印 1 张忍者食物）、双持（复制 2 张）、拿盐弄模糊不清（变化 1 张）。</item>
/// </list>
///
/// ⚠ 这是**纯展示**用的判定（算错最坏就是多/少一个图标），绝不参与任何结算。
/// </summary>
internal static class GiveCardsMath
{
    /// <summary>
    /// 这张牌打出后，**每位真人玩家**会拿到几张「不是状态牌」的牌（0 = 没有这份意图）。
    /// </summary>
    internal static int GivenToPlayers(CardModel? card, CharBossMonster? boss)
    {
        try
        {
            if (card == null || boss == null) return 0;
            string entry = BossDamagePredictor.EntryOf(card);
            if (entry.Length == 0) return 0;

            // ① 华丽猎：华丽收场 ⇒ 每位玩家 3 张小刀（恐惧模式只是换落点，张数不变）
            if (string.Equals(entry, "GRAND_FINALE", StringComparison.Ordinal)
                && GrandFinaleSilentScript.IsGrandFinale(boss))
                return Math.Max(1, GrandFinaleSilentScript.ShivsPerGrandFinale);

            // ② 愤怒战：她打出「愤怒」⇒ 群情激奋 ⇒ 每位玩家弃牌堆 1 张愤怒
            if (string.Equals(entry, "ANGER", StringComparison.Ordinal))
            {
                bool rage = false;
                try { rage = boss.Creature?.GetPower<Powers.IroncladRagePower>() != null; } catch { rage = false; }
                if (rage) return 1;
            }

            // ③ 嘉豪忍：I SEE YOU —— 她自己印出来的牌，同一时机给每位玩家一张
            if (boss is NinjaJiahaoBoss) return JiahaoPrintCount(card, entry);
        }
        catch { /* 纯展示，失败就当没有 */ }
        return 0;
    }

    /// <summary>
    /// 嘉豪忍这张牌会印出几张（= 每位玩家会拿到几张）。
    /// 点名表是给她**剧本里真的会印**的那几张；其余靠 `CardBehaviorScan` 的「印牌」兜底按 1 张。
    /// </summary>
    private static int JiahaoPrintCount(CardModel? card, string entry)
    {
        switch (entry)
        {
            // 「佛和神呐」：`LexJiahaoMechanics.EnsureGodFoodAsync` ⇒ 1 张忍者食物（勒里酥 / 蒙古香蕉）
            case "LEX_NINJA2_CARD_GOD_AND_BUDDHA": return 1;
            // 「双持」：把手里一张牌复制 2 张（用户 2026-12-17 T1 口径：「艾伦·沃克+ ×2（双持复制的两张）」）
            case "DUAL_WIELD": return 2;
            // 「拿盐弄模糊不清」：把一张牌**变化**掉 ⇒ 印出 1 张新牌（用户口径「变化牌也算」）
            case "LEX_NINJA2_CARD_SALT_STEALTH": return 1;
        }
        // 兜底：OnPlay 里看得出会「印牌」（`CardPileCmd.AddGeneratedCardToCombat` / `CreateCard`）⇒ 按 1 张
        try
        {
            var reasons = CardBehaviorScan.ReasonsOf(card);
            if (reasons != null && reasons.Contains("印牌")) return 1;
        }
        catch { /* 忽略 */ }
        return 0;
    }
}
