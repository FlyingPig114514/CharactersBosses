using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Cards;
using MegaCrit.Sts2.Core.Nodes.Screens;
using MegaCrit.Sts2.Core.Nodes.Screens.CardLibrary;

namespace CharacterBosses.Patches;

/// <summary>
/// **华丽猎的抽牌堆按真实顺序显示**（用户 2026-12-15：「我希望不装随机数预测玩家也能看到她真实的
/// 抽牌堆牌序，并且不影响玩家看自己的抽牌堆牌序（仍然是系统默认）」）。
///
/// 为什么需要它（反编译 `NCardPileScreen.OnPileContentsChanged`，0.115）：
/// <code>
///   var list = Pile.Cards;
///   if (Pile.Type == PileType.Draw)
///       list = list.OrderBy(x =&gt; x.Rarity).ThenBy(x =&gt; x).ToList();   // ★ 原版会把抽牌堆按稀有度重排
///   grid.SetCards(list, Pile.Type, [SortingOrders.Ascending]);
/// </code>
/// ⇒ 不装「随机数预测」时，玩家点开**任何人的**抽牌堆看到的都是「按稀有度分组」的牌单，
/// 看不出先后（弃牌堆 / 消耗堆不排序，所以那两堆本来就是真实顺序）。
/// 「随机数预测」的冰冻之眼（`FrozenEyeCardPileScreenPatches`）也是挂在同一个方法上、
/// 用 `prefix 返回 false` 顶掉原版、改成 `grid.SetCards(Pile.Cards 原样, Draw, [Ascending])`。
///
/// 本补丁做同一件事，但**只对她（华丽猎）的抽牌堆**生效：
///   · 别的牌堆（玩家自己的抽牌堆 / 弃牌堆 / 消耗堆）⇒ 前缀返回 `true`，**一个字节不碰**
///     ⇒ 玩家自己的抽牌堆仍然走原版（或随机数预测）那套默认行为；
///   · 她的抽牌堆 ⇒ 按 `Pile.Cards` 原样（堆顶在前）铺开，且以后每次内容变化都按真实顺序刷新。
///
/// 和「随机数预测」的关系：两个前缀都以「返回 false 跳过原版」的方式工作，谁先跑不重要
/// （两边铺的都是真实顺序）——它装的 `FrozenEyeDrawPileView` 还会在末尾接上「预测的洗牌结果」，
/// 那条更全，本补丁不抢：只要它先跑（Harmony 前缀按注册顺序），它铺完我们不会再跑。
/// 纯读牌堆 + 纯 UI，不改任何战斗状态 ⇒ 联机确定性零影响。
/// </summary>
[HarmonyPatch(typeof(NCardPileScreen), "OnPileContentsChanged")]
internal static class SlyDrawPileOrderPatch
{
    private static readonly FieldInfo? GridField = AccessTools.Field(typeof(NCardPileScreen), "_grid");

    private static int _logs;

    private static bool Prefix(NCardPileScreen __instance)
    {
        try
        {
            var pile = __instance?.Pile;
            if (pile == null || pile.Type != PileType.Draw) return true;          // 只管抽牌堆
            if (!UI.BossPileButtons.IsHerDrawPile(pile)) return true;             // 不是她的 ⇒ 交还原版

            var grid = GridField?.GetValue(__instance) as NCardGrid;
            if (grid == null) return true;

            IReadOnlyList<CardModel> cards = pile.Cards;
            var order = new List<SortingOrders> { SortingOrders.Ascending };     // Ascending = 不排序，保持给定顺序
            grid.SetCards(cards, PileType.Draw, order, null);

            if (_logs++ < 30)
            {
                var names = new List<string>();
                for (int i = 0; i < cards.Count && i < 40; i++)
                {
                    try { names.Add(cards[i]?.Id.Entry ?? "?"); } catch { names.Add("?"); }
                }
                Logger.Log($"[CharBoss] 华丽猎抽牌堆：按**真实顺序**显示（{cards.Count} 张，堆顶在前）" +
                           $" [{string.Join(",", names)}]");
            }
            return false;      // 跳过原版（原版会按稀有度重排）
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 华丽猎抽牌堆按真实顺序显示失败（这一次交还原版）: " + e.Message);
            return true;
        }
    }
}
