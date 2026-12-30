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

    // ── ★★★ v0.2.1750（用户 2026-12-30）：真正把它接上 ─────────────────────────
    //   用户问「斗兽场做过根除骨的斗蛐蛐适配，现在这个模组好像没有？」⇒ 核查发现这套「意图费用」
    //   从 v0.2.1125 写好之后**一个调用点都没有**（只有自检日志）。现在接到两处：
    //     · 根除骨「预借时间」——对面是**原版怪**时按它每招的意图费用累计（满门槛就眩晕它 + 她 +1 能量）；
    //     · 刀猎「袖里乾坤」——对面是原版怪时，「耗能 ≥ 2」改成「这一招的意图费用 ≥ 2」。
    //   档位按用户口径（2026-12-30 选）：查 `ModelDb.AllEncounters` 里包含这只怪的遭遇的 `RoomType`，
    //   Boss > 精英 > 普通。

    /// <summary>单个意图属于哪一档（用户口径的 6 档）；休眠 / 眩晕 / 认不出 ⇒ null（= 0 费）。</summary>
    internal static ArenaIntentFlavor? FlavorOf(MegaCrit.Sts2.Core.MonsterMoves.Intents.AbstractIntent? intent)
    {
        try
        {
            switch (intent)
            {
                case null: return null;
                case MegaCrit.Sts2.Core.MonsterMoves.Intents.SleepIntent: return null;   // 休眠意图 = 0 费
                case MegaCrit.Sts2.Core.MonsterMoves.Intents.StunIntent: return null;    // 眩晕不是真意图
                case MegaCrit.Sts2.Core.MonsterMoves.Intents.AttackIntent: return ArenaIntentFlavor.Offensive;
                case MegaCrit.Sts2.Core.MonsterMoves.Intents.DefendIntent: return ArenaIntentFlavor.Defensive;
                case MegaCrit.Sts2.Core.MonsterMoves.Intents.HealIntent: return ArenaIntentFlavor.Defensive;
                case MegaCrit.Sts2.Core.MonsterMoves.Intents.BuffIntent: return ArenaIntentFlavor.Buff;
                case MegaCrit.Sts2.Core.MonsterMoves.Intents.DebuffIntent: return ArenaIntentFlavor.Malice;
                case MegaCrit.Sts2.Core.MonsterMoves.Intents.CardDebuffIntent: return ArenaIntentFlavor.Malice;
                case MegaCrit.Sts2.Core.MonsterMoves.Intents.SummonIntent: return ArenaIntentFlavor.Summon;
                case MegaCrit.Sts2.Core.MonsterMoves.Intents.StatusIntent: return ArenaIntentFlavor.Strategy;
                case MegaCrit.Sts2.Core.MonsterMoves.Intents.EscapeIntent: return ArenaIntentFlavor.Strategy;
                case MegaCrit.Sts2.Core.MonsterMoves.Intents.HiddenIntent: return ArenaIntentFlavor.Strategy;
                case MegaCrit.Sts2.Core.MonsterMoves.Intents.UnknownIntent: return ArenaIntentFlavor.Strategy;
                default: return ArenaIntentFlavor.Strategy;
            }
        }
        catch { return null; }
    }

    /// <summary>
    /// 这只怪这一招的「费用」（= 它这一手要花的「能量」）。休眠 / 眩晕 / 没有意图 ⇒ 0。
    /// </summary>
    internal static decimal CostOfMove(MegaCrit.Sts2.Core.Models.MonsterModel? monster)
    {
        try
        {
            if (monster == null) return 0m;
            var move = monster.NextMove;
            if (move == null) return 0m;
            try
            {
                if (string.Equals(move.Id, MegaCrit.Sts2.Core.Models.MonsterModel.stunnedMoveId, StringComparison.Ordinal))
                    return 0m;
            }
            catch { /* 忽略 */ }

            var intents = move.Intents;
            if (intents == null || intents.Count == 0) return 0m;

            var flavors = new List<ArenaIntentFlavor>();
            foreach (var it in intents)
            {
                var f = FlavorOf(it);
                if (f.HasValue) flavors.Add(f.Value);
            }
            if (flavors.Count == 0) return DormantCost;

            return Compute(TierOf(monster), flavors);
        }
        catch { return 0m; }
    }

    /// <summary>怪物档位（按它在 `ModelDb.AllEncounters` 里出现的遭遇的 `RoomType`：Boss &gt; 精英 &gt; 普通）。</summary>
    private static readonly Dictionary<string, ArenaMonsterTier> _tierCache = new(StringComparer.Ordinal);

    internal static ArenaMonsterTier TierOf(MegaCrit.Sts2.Core.Models.MonsterModel? monster)
    {
        try
        {
            if (monster == null) return ArenaMonsterTier.Minion;
            string entry;
            try { entry = monster.Id.Entry ?? string.Empty; } catch { entry = string.Empty; }
            if (entry.Length == 0) return ArenaMonsterTier.Minion;
            if (_tierCache.TryGetValue(entry, out var cached)) return cached;

            var tier = ArenaMonsterTier.Minion;
            try
            {
                foreach (var enc in MegaCrit.Sts2.Core.Models.ModelDb.AllEncounters)
                {
                    if (enc == null) continue;
                    bool contains = false;
                    try
                    {
                        var all = enc.AllPossibleMonsters;
                        if (all != null)
                        {
                            foreach (var m in all)
                            {
                                if (m == null) continue;
                                string me;
                                try { me = m.Id.Entry ?? string.Empty; } catch { me = string.Empty; }
                                if (string.Equals(me, entry, StringComparison.Ordinal)) { contains = true; break; }
                            }
                        }
                    }
                    catch { contains = false; }
                    if (!contains) continue;

                    MegaCrit.Sts2.Core.Rooms.RoomType rt;
                    try { rt = enc.RoomType; } catch { continue; }
                    if (rt == MegaCrit.Sts2.Core.Rooms.RoomType.Boss) { tier = ArenaMonsterTier.Boss; break; }
                    if (rt == MegaCrit.Sts2.Core.Rooms.RoomType.Elite) tier = ArenaMonsterTier.Elite;
                }
            }
            catch { /* 忽略：退回小怪 */ }

            _tierCache[entry] = tier;
            return tier;
        }
        catch { return ArenaMonsterTier.Minion; }
    }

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
