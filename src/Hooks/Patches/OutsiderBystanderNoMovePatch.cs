using System;
using System.Threading.Tasks;
using HarmonyLib;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Models;
using CharacterBosses.Core;

namespace CharacterBosses.Patches;

/// <summary>
/// 方外人（The Outsider）「**旁观**」：**Boss 对玩家卡牌位置的移动**也要被拦掉
/// （用户 2026-11-30：「只要处于旁观，任何干涉都要被拦掉。如果玩家处于旁观，
/// boss 对玩家卡牌位置的移动也要被拦掉，而玩家自己用牌、能力、遗物等造成的卡牌移动不要拦。
/// **不能直接用敌方回合，可能得看来源**」）。
///
/// ## 为什么不能按「敌方回合」判
/// 玩家自己的遗物 / 能力 / 状态机也会在敌方回合里动牌（例如回合结束的弃牌、被动返手、
/// 各种「每当…就把牌…」）。按回合判会把这类**他自己的**行为一起拦掉 ⇒ 破坏他的角色。
///
/// ## 判据：来源
/// 只有 <see cref="OutsiderCompat.BossActing"/> 圈出来的那段代码（我们的
/// <c>CharBossMonster.PlayOne</c> 与少数几个不在出牌链里的 Boss 能力）里，
/// `BossIsActing` 才为真。所以这条补丁只拦「**本模组 Boss 造成的**」移动：
///   · 全知全能「通晓万物」把他的手牌/抽牌堆的牌弃掉；
///   · 疾风连击把他弃牌堆的牌捞回手牌；
///   · 她打出的某张牌，其 `OnPlay` 里对玩家牌堆做的任何移动。
/// 他自己的出牌、遗物、能力造成的移动**完全不受影响**。
///
/// ## 拦法
/// 返回一个 `success = false` 的 <see cref="CardPileAddResult"/>（和原版「这次加不进去」同一种结果），
/// 调用方（我们的 Boss 代码 / 原版卡牌行为）本来就都得处理失败返回，不会因此崩。
/// </summary>
[HarmonyPatch(typeof(CardPileCmd), nameof(CardPileCmd.Add),
              new[] { typeof(CardModel), typeof(PileType), typeof(CardPilePosition), typeof(AbstractModel), typeof(bool) })]
internal static class OutsiderBystanderNoMovePatch
{
    private static int _logs;

    [HarmonyPrefix]
    private static bool Prefix(CardModel? card, PileType newPileType, ref Task<CardPileAddResult> __result)
    {
        try
        {
            if (!OutsiderCompat.BossIsActing) return true;                 // 不是 Boss 造成的 ⇒ 放行
            if (card == null) return true;
            if (!OutsiderCompat.PlayerIsBystander(card.Owner)) return true; // 目标不是旁观的玩家 ⇒ 放行

            string entry;
            try { entry = card.Id.Entry; } catch { entry = card.GetType().Name; }
            if (_logs++ < 20)
            {
                Logger.Log($"[CharBoss] 方外人「旁观」：拦下 Boss 把 {card.Owner?.Creature?.Name ?? "?"} 的 " +
                           $"{entry} 移到 {newPileType} —— 旁观免疫一切干涉");
            }

            __result = Task.FromResult(new CardPileAddResult
            {
                success = false,
                cardAdded = card,
                oldPile = null,
                targetPile = PileType.None,
                modifyingModels = null,
            });
            return false;
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 方外人「旁观」移动拦截失败（放行）: " + e.Message);
            return true;
        }
    }
}
