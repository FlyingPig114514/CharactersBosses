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
/// ⇒ `CardModel.FromSerializable` → `AfterDeserialized` 重建出来的实例只剩 `CanonicalKeywords`。
/// 作者自己那批藏品牌（`Collector.CollectorCode.Cards.Token.Collectible`）在
/// `AfterDeserialized()` 里每次重建都补一遍（反编译：
/// `if (!Keywords.Contains(Ethereal)) AddKeyword(Ethereal);`
/// `if (Type != Power && !Keywords.Contains(Exhaust)) AddKeyword(Exhaust);`）
/// —— 这正是「藏品牌都有虚无、非能力牌再加消耗」的出处。
/// 我们的藏品是**原版牌**、没有那个基类 ⇒ 重建后关键词就没了（藏品册里看不到、
/// 从藏品堆打出来的那份也没有；只有刚从 Boss 手里掉出来那张有）。
///
/// 这里照作者的写法补上，并且**只在战斗中**补（门在
/// <see cref="Core.DownfallCollectibleCompat.RebuildForCombatDepth"/>：
/// 由 `CollectiblesModel.GetCollectibles` 的前缀在 `player.PlayerCombatState != null` 时打开）。
///   · `CollectorModel.BeforeCombatStart` 里那条 GetCollectibles → `FromSerializable` 是
///     **两端都会跑**的同步路径 ⇒ 加完两端一致（不会再出现 v0.2.239 那种
///     「只有渲染了藏品册的那一端才加」⇒ 关键词不一致 ⇒ 联机不同步）；
///   · 地图上翻藏品册那一次是纯本地界面实例，不会碰任何会进校验和的状态。
///
/// 另外还在 `CardPile.AddInternal` 上兜一层：真被放进收藏家的「藏品堆」（Downfall 的
/// `CollectorPile.Collected`）时再确认一次（`MutableClone` 万一没带上关键词也不会漏）。
/// </summary>
[HarmonyPatch]
internal static class CollectibleKeywordReapplyPatch
{
    private static int _logs;

    /// <summary>`CardModel.FromSerializable` 末尾会调 `AfterDeserialized()`（protected virtual）。</summary>
    [HarmonyPatch(typeof(CardModel), "AfterDeserialized")]
    [HarmonyPostfix]
    public static void AfterDeserializedPostfix(CardModel __instance)
    {
        try
        {
            if (__instance == null) return;
            if (Core.DownfallCollectibleCompat.RebuildForCombatDepth <= 0) return;   // 不在战斗内的重建 ⇒ 不动
            Reapply(__instance, "重建");
        }
        catch { /* 纯兜底 */ }
    }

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
