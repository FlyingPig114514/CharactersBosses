using System;
using System.Collections.Generic;

namespace CharacterBosses.Core;

/// <summary>意图的「类型修正」档位（用户 2026-12-07 口径）。</summary>
internal enum ArenaIntentFlavor
{
    /// <summary>攻势</summary>
    Offensive,
    /// <summary>策略</summary>
    Strategy,
    /// <summary>恶意</summary>
    Malice,
    /// <summary>召唤</summary>
    Summon,
    /// <summary>强化</summary>
    Buff,
    /// <summary>守势</summary>
    Defensive,
}

/// <summary>怪物档位（决定基础费）。</summary>
internal enum ArenaMonsterTier
{
    /// <summary>小怪：基础 1</summary>
    Minion,
    /// <summary>精英：基础 1.5</summary>
    Elite,
    /// <summary>Boss：基础 2</summary>
    Boss,
}

/// <summary>
/// **斗兽场里「怪物意图的费用」** —— 纯计算，不显示、不接任何 UI（用户 2026-12-07：「只算不显示」）。
///
/// ==================== 用户给的口径（原话，别改写） ====================
/// <code>
/// 休眠意图：0费
/// 以攻击意图为例：
///   小怪基础：1费
///   精英基础：1.5费（虽然游戏中没有1.5费）
///   boss基础：2费
/// 修正：
///   攻势/策略：0
///   恶意/召唤：1
///   强化/守势：-1（最低为0）
/// 若为复合意图，每多一个加1，此数值也收修正影响
/// 例：女王-恐惧之初（boss，策略+恶意）：2（boss基础）+1（恶意修正）+1（复合意图，每额外有一个意图多一个）+0（策略修正）=4。
/// 例：实验体-颅骨重击：2（boss基础）+1（每额外有一个意图多一个）+0（策略修正）=3。
/// </code>
///
/// ⚠ **复合奖励按「平的 +1」实现**（每个额外子意图 +1），因为只有这样才能复现用户给的那两个例子：
///   若让「复合的 +1 也逐个子意图吃修正」，女王那条会变成 <c>2 + 1 + 2 = 5</c>，与例子冲突。
///   用户的选项点的是「复合的 +1 也吃修正（被 −1 抵消）」—— 这里落成：
///   **负数修正可以吃掉复合奖励，最后整体夹到 0**（也就是「最低为0」那条）。
///   要改成另一种口径，只改 <see cref="Compute"/> 里算 composite 的那一行。
/// </summary>
internal static class ArenaIntentCost
{
    /// <summary>休眠意图 = 0 费。</summary>
    internal const decimal DormantCost = 0m;

    /// <summary>基础费按档位取。</summary>
    internal static decimal BaseCost(ArenaMonsterTier tier) => tier switch
    {
        ArenaMonsterTier.Minion => 1m,
        ArenaMonsterTier.Elite => 1.5m,
        ArenaMonsterTier.Boss => 2m,
        _ => 2m,
    };

    /// <summary>单个子意图的修正。</summary>
    internal static decimal Correction(ArenaIntentFlavor flavor) => flavor switch
    {
        ArenaIntentFlavor.Offensive => 0m,
        ArenaIntentFlavor.Strategy => 0m,
        ArenaIntentFlavor.Malice => 1m,
        ArenaIntentFlavor.Summon => 1m,
        ArenaIntentFlavor.Buff => -1m,
        ArenaIntentFlavor.Defensive => -1m,
        _ => 0m,
    };

    /// <summary>
    /// 复合 / 单体意图的费用。
    /// <paramref name="flavors"/> 为空 ⇒ 当作**休眠意图**，返回 0。
    /// </summary>
    internal static decimal Compute(ArenaMonsterTier tier, IReadOnlyList<ArenaIntentFlavor>? flavors)
    {
        if (flavors == null || flavors.Count == 0) return DormantCost;

        decimal total = BaseCost(tier);
        for (int i = 0; i < flavors.Count; i++) total += Correction(flavors[i]);

        // 复合奖励：每个**额外**子意图 +1（平的，不逐子意图吃修正）
        total += Math.Max(0, flavors.Count - 1);

        return total < 0m ? 0m : total;      // 「最低为0」
    }

    /// <summary>单体意图的便捷重载。</summary>
    internal static decimal Compute(ArenaMonsterTier tier, ArenaIntentFlavor flavor) =>
        Compute(tier, new[] { flavor });

    /// <summary>
    /// 自检（用户给的两条例子的当断言）：数值不对就往日志里喊，别静默算错。
    /// 由 <see cref="ColosseumCompat.LogOnce"/> 在装了斗兽场时调一次。
    /// </summary>
    private static bool _selfChecked;

    internal static void SelfCheck()
    {
        if (_selfChecked) return;
        _selfChecked = true;
        try
        {
            // 女王-恐惧之初（boss，策略 + 恶意）= 2 + 1 + 0 + 1 = 4
            decimal queen = Compute(ArenaMonsterTier.Boss,
                new[] { ArenaIntentFlavor.Strategy, ArenaIntentFlavor.Malice });
            // 实验体-颅骨重击（boss，策略 + 另一段）= 2 + 0 + 1 = 3
            decimal subject = Compute(ArenaMonsterTier.Boss,
                new[] { ArenaIntentFlavor.Strategy, ArenaIntentFlavor.Offensive });

            bool ok = queen == 4m && subject == 3m;
            Logger.Log($"[CharBoss] 意图费用自检：女王-恐惧之初={queen}（应 4） 实验体-颅骨重击={subject}（应 3）" +
                       $" ⇒ {(ok ? "OK" : "⚠ 公式与用户口径不一致，去查 ArenaIntentCost.Compute")}" +
                       "（口径：基础+Σ修正+(子意图数−1)，休眠=0，最低 0；只算不显示）");
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 意图费用自检失败: " + e.Message);
        }
    }
}
