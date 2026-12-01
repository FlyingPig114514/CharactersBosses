using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using HarmonyLib;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;
using CharacterBosses.Core;

namespace CharacterBosses.Patches;

/// <summary>
/// 方外人（The Outsider）「**旁观**」姿态下的「**塞牌**」免疫 —— 补齐它自己没覆盖的那条路。
///
/// ## 对方已经挡住的
/// 它自己挂了 `CardPileCmd.AddGeneratedCardToCombat` 的**单张**重载
/// （`(CardModel, PileType, Player creator, CardPilePosition)`），
/// 逻辑是「`owner.Character is TheOutsider` 且 `creator` 不是他自己 ⇒ 旁观时挡下」。
///
/// ## 漏过去的那条
/// 本模组的 Boss 塞牌**大量走列表重载** `AddGeneratedCardsToCombat(IEnumerable&lt;CardModel&gt;, …)`
/// （添柴印牌、愤怒复制品、蛇形「烟尘」、支配塞牌、同步塞牌、仆从储…），
/// 那条路完全没有判定 ⇒ 方外人在旁观时照样会被塞牌。
///
/// ## 我们的做法（用户 2026-11-30：「看看『旁观』有没有拦住所有 boss 会影响他的行为，比如塞牌」）
/// 在**列表重载**上挂前缀：**只**把这批牌里「主人正在旁观」的那些剔掉，
/// 其它牌（包括我们 Boss 自己的牌）原样交给原版处理：
///   · 剔完还有牌 ⇒ 把 `cards` 换掉，继续走原版（原版的返回值只对应剩下的牌）；
///   · 剔完一张不剩 ⇒ 直接返回一段**与输入等长**的失败结果（`CardPileAddResult.success = false`），
///     因为原版 `AddGeneratedCardToCombat` 会 `(await …)[0]` 取第一个元素，返回空列表会下标越界
///     （本模组在「仆从储」上踩过这个坑，见 `MinionBossCardBlockPatch` 的注释）。
///
/// 快速短路：方外人没装 / 场上没人旁观 ⇒ 立刻 `return true`，一个字节都不影响。
/// </summary>
[HarmonyPatch(typeof(CardPileCmd), nameof(CardPileCmd.AddGeneratedCardsToCombat),
              new[] { typeof(IEnumerable<CardModel>), typeof(PileType), typeof(Player), typeof(CardPilePosition) })]
internal static class OutsiderBystanderNoShovePatch
{
    private static int _logs;

    [HarmonyPrefix]
    private static bool Prefix(ref IEnumerable<CardModel> cards, PileType newPileType, Player? creator,
                              ref Task<IReadOnlyList<CardPileAddResult>> __result)
    {
        try
        {
            if (!OutsiderCompat.Installed) return true;
            if (cards == null) return true;

            // 先把这批牌抄一遍（原版参数是 IEnumerable，可能要枚举多次）
            var input = new List<CardModel>();
            foreach (var card in cards) { if (card != null) input.Add(card); }
            if (input.Count == 0) return true;

            // 没有一位主人在旁观 ⇒ 原样
            bool anyBystander = false;
            foreach (var card in input)
            {
                if (OutsiderCompat.PlayerIsBystander(card.Owner)) { anyBystander = true; break; }
            }
            if (!anyBystander) return true;

            var keep = new List<CardModel>(input.Count);
            foreach (var card in input)
            {
                if (OutsiderCompat.PlayerIsBystander(card.Owner))
                {
                    string entry;
                    try { entry = card.Id.Entry; } catch { entry = card.GetType().Name; }
                    if (_logs++ < 20)
                    {
                        Logger.Log($"[CharBoss] 方外人「旁观」：拦下往 {card.Owner?.Creature?.Name ?? "?"} 牌堆塞的 " +
                                   $"{entry}（{newPileType}）—— 旁观免疫干涉");
                    }
                    continue;
                }
                keep.Add(card);
            }

            if (keep.Count == input.Count) return true;        // 一张都没被拦（理论到不了这里）

            if (keep.Count > 0)
            {
                cards = keep;                                   // 只把剩下的交给原版
                return true;
            }

            // 全部挡下 ⇒ 返回与输入等长的「失败」结果，避免调用方下标越界
            var stub = new List<CardPileAddResult>(input.Count);
            for (int i = 0; i < input.Count; i++)
            {
                stub.Add(new CardPileAddResult
                {
                    success = false,
                    cardAdded = input[i],
                    oldPile = null,
                    targetPile = PileType.None,
                    modifyingModels = null,
                });
            }
            __result = Task.FromResult<IReadOnlyList<CardPileAddResult>>(stub);
            return false;
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 方外人「旁观」塞牌拦截失败（放行）: " + e.Message);
            return true;
        }
    }
}
