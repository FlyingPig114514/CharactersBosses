using System;
using System.Reflection;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Models;

namespace CharacterBosses.Patches;

/// <summary>
/// ★★★ v0.2.1636（用户 2026-12-25：「收藏家那的藏品目前是都具有虚无、技能和攻击还具有消耗吗」）：
/// **从藏品堆重建出来的藏品也要带虚无 / 消耗**（能力牌只有虚无）。
///
/// `SerializableCard` 只存 id / 升级 / 附魔 / Props / 楼层，**不存关键词**
/// ⇒ `CardModel.FromSerializable` 重建出来的实例只剩 `CanonicalKeywords`。
/// 作者自己那批藏品牌（`Collector.CollectorCode.Cards.Token.Collectible`）在
/// `AfterDeserialized()` 里每次重建都补一遍（反编译：
/// `if (!Keywords.Contains(Ethereal)) AddKeyword(Ethereal);`
/// `if (Type != Power && !Keywords.Contains(Exhaust)) AddKeyword(Exhaust);`）
/// —— 这正是「藏品牌都有虚无、非能力牌再加消耗」的出处。
/// 我们的藏品是**原版牌**、没有那个基类 ⇒ 重建后关键词就丢了。
///
/// ★★★ v0.2.1654（用户 2026-12-26 追问联机不同步）：**「重建后补词」统一收到
/// `CollectiblesModel.GetCollectibles` 的后置里**（见
/// <see cref="Core.DownfallCollectibleCompat"/> 里 `AfterGetCollectibles` 的注释），
/// 这里**只留「进藏品堆」这一层兜底**：
///   · 以前这里给 `CardModel.AfterDeserialized` 挂**全局**后置、靠「战斗中」这个门决定加不加 ⇒
///     门开着时**任何**我们掉落表里那几个 id 的重建都会被打上虚无/消耗（包括玩家自己那张同名
///     原版牌的重建），而门是前缀 ++ / 后置 -- 的计数器（`GetCollectibles` 抛异常会残留）、
///     「战斗中」又比「同步路径」宽（战斗中打开藏品册一样开门）⇒ 只要哪次只在一端加了，
///     就会重现用户报的那种 divergence（一端 `Keywords: Ethereal`、另一端没有）。
///   · 现在「重建后补词」只在 `GetCollectibles` 那一个点做（那批实例就是收藏家的藏品份），
///     全局后置整条删除。
///   · 底下这条 `CollectorPile.AddInternal` 留着：牌真被放进收藏家的藏品堆时再确认一次
///     （`MutableClone` 万一没带上关键词也不会漏；这条是两端都会跑的同步路径）。
/// </summary>
[HarmonyPatch]
internal static class CollectibleKeywordReapplyPatch
{
    private static int _logs;

    /// <summary>把牌放进藏品堆时再确认一次（Downfall 的 `CollectorPile.Collected`）。</summary>
    [HarmonyPatch(typeof(CardPile), nameof(CardPile.AddInternal))]
    [HarmonyPrefix]
    public static void AddInternalPrefix(CardPile __instance, CardModel card)
    {
        try
        {
            if (__instance == null || card == null) return;
            string tn = __instance.GetType().FullName ?? string.Empty;
            if (!tn.Contains("CollectorPile", StringComparison.Ordinal)) return;   // 只认收藏家的藏品堆
            Reapply(card, "进藏品堆");
        }
        catch { /* 纯兜底 */ }
    }

    private static void Reapply(CardModel card, string where)
    {
        string entry;
        try { entry = card.Id.Entry; } catch { return; }
        if (!Core.DownfallCollectibleCompat.IsOurCollectible(entry)) return;      // 只碰我们掉落表里那几张

        bool hadEthereal = false, hadExhaust = false;
        try
        {
            hadEthereal = card.Keywords.Contains(CardKeyword.Ethereal);
            hadExhaust = card.Keywords.Contains(CardKeyword.Exhaust);
        }
        catch { /* 忽略 */ }

        Core.DownfallCollectibleCompat.ApplyCollectibleKeywords(card);
        // ★ v0.2.1655：进过收藏家藏品堆的这张就是「藏品份」⇒ 打上能进存档的标记
        //   （`MutableClone` 出来的新实例也在这里被登记上，以后写盘/读档都认得出它）。
        CollectibleCopyMarker.Mark(card);

        if (_logs++ < 24 && (!hadEthereal || !hadExhaust))
        {
            bool power = false;
            try { power = card.Type == CardType.Power; } catch { power = false; }
            Logger.Log($"[CharBoss] 收藏家藏品（{where}）：{entry} 补回关键词 —— " +
                       $"虚无={(hadEthereal ? "原有" : "已加")}、" +
                       (power ? "消耗=不加（能力牌只有虚无）" : $"消耗={(hadExhaust ? "原有" : "已加")}"));
        }
    }
}
