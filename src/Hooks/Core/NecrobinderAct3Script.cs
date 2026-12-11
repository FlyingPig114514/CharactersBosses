using System;
using System.Collections.Generic;
using MegaCrit.Sts2.Core.Models.Cards;
using MegaCrit.Sts2.Core.Models.Relics;

namespace CharacterBosses.Core;

/// <summary>
/// 第三幕「**根除骨**」（亡灵契约师）的剧本与卡组 —— 用户设计。
///
/// ## 0.115 版剧本（★ 2026-12-11，只编译进 `STS2_115`）
/// 起因：0.115 把「恐惧」（`Fear`）从**攻击牌**改成**技能牌**（0.113「1 费：7 伤 + 1 易伤」⇒
/// 0.115「1 费：不再造成伤害，改 2 层易伤，升级 3 层」），用户的判断是「根除骨受影响较大」，
/// 于是重排了整条意图链（逐字见 <see cref="Build"/> 里 115 分支的注释）：
/// 1 不变 → 2 出击/重压/违逆 → 3 吸引仇恨/能量汲取/根除（保留）→ 4 死亡之舞/根除/钙化/洁净（不出）
/// → 5 洗牌；吸引仇恨/违逆+/根除（保留）→ 6 戳击/重压(0费)/根除/恐惧+ → 7 洁净/出击/能量汲取，之后 5～7 循环。
/// 配套的「能量汲取」升级顺序也换了：<b>违逆+恐惧 → 吸引仇恨+戳击 → 根除+重压 → 出击+洁净</b>（洁净与出击一开始都是**未升级**的，第 4 次能量汲取才把它们变成升级版）
/// （见 `CharBossMonster.DrainUpgradeOrderAct3`）。
///
/// ## 113 及更早（旧剧本，原样保留）
///   · 血上限 66 基础（第三幕涅奥祝福 +480 = 拾起 120 + 每幕 180×2）＋ 布质果实 +31 ⇒ **577**。
///     ⚠ 那 +31 由遗物自己加，这里**不要**再写进 Hp。
///   · 特殊效果「预借时间」：你每花费 10 能量 → 玩家 +1 层原版预借时间、亡灵契约师 +1 能量（冰淇淋能存到下回合）。
///     累计触发、回合内可叠加。
///   · 第 2、6 回合的「根除」**即使有费也不出**，留在手里下回合照常出（<c>HoldInstead</c>）。
///   · 第 3 回合「钙化」附魔**播种**（打出时 +1 费）；根除会正常触发象牙麻将牌回费。
///   · 7 回合，之后 **5～7 循环**；循环里「能量汲取」的升级顺序：先根除+重压、再出击。
///
/// 两种版本的共同点：血量、卡组、遗物、特殊效果「预借时间」全部不变；第 3 幕默认能量 4
/// （`BossDefs` 的 `Energy = { 3, 3, 4, 4 }`），所以新剧本每一回合的牌都在 4 费以内打得完。
/// </summary>
public static class NecrobinderAct3Script
{
    public static BossScript Build()
    {
#if STS2_115
        // ★ 2026-12-11（用户按 0.115 重做后的「恐惧」重新排的意图，只给 115 用）：
        //   1. 戳击、恐惧、友谊（**不变**）
        //   2. 出击、重压、违逆
        //   3. 吸引仇恨、能量汲取、根除（保留在手，不出）
        //   4. 死亡之舞、根除、钙化、洁净+（不出）   ← 2026-12-11 用户：「死亡之舞移除播种」⇒ 115 里没有附魔
        //   5. 洗牌；吸引仇恨、违逆+、根除（保留在手，不出）
        //   6. 戳击、重压（0 费）、根除、恐惧+
        //   7. 洁净、出击、能量汲取
        //   之后 5～7 循环（LoopFrom=5 / LoopLength=3 不变）。
        //
        // 费用（用户 2026-12-11 订正过我的错算）：
        //   · 第 1 回合 **2 费**，之后每回合 **3 费** —— 冰淇淋（IceCream）会把多余能量留到下回合；
        //   · 「重压」**始终 0 费** ⇒ 这里写死（CostThisTurn = 0，改的是这一张实例的 EnergyCost，
        //     所以卡面、意图、真正扣的能量三者一致）；
        //   · 象牙麻将牌（原版条件：这张牌实际花费 **≥3 能量**时回 1 费）—— 根除是 0 费牌，
        //     **不计入预算**（宁可少算不多算；每回合的牌本来在 3 费内就装得下，多出来的费留给下回合）。
        var turns = new List<BossTurn>
        {
            TE("", 1, 2,
                C<Poke>(), C<Fear>(), C<Friendship>()),

            TE("出击、重压、违逆", 2, 3,
                C<Unleash>(), FreeFlatten(), C<Defy>()),

            TE("吸引仇恨、能量汲取、根除（保留在手，不出）", 3, 3,
                C<PullAggro>(), C<DrainPower>(), Hold<Eradicate>()),

            TE("死亡之舞、根除、钙化、洁净（不出）", 4, 3,
                C<DanseMacabre>(), C<Eradicate>(),
                C<Calcify>(), NoPlay<Cleanse>()),

            TE("洗牌；吸引仇恨、违逆+、根除（保留在手，不出）", 5, 3,
                C<PullAggro>(), C<Defy>(true), Hold<Eradicate>()),

            TE("戳击、重压（0 费）、根除、恐惧+", 6, 3,
                C<Poke>(), FreeFlatten(), C<Eradicate>(), C<Fear>(true)),

            TE("洁净、出击、能量汲取", 7, 3,
                C<Cleanse>(), C<Unleash>(), C<DrainPower>()),
        };
#else
        // 113 及更早的剧本（原样保留）。费用与「重压」0 费是**卡组事实**，两个版本都按同一套写死。
        var turns = new List<BossTurn>
        {
            TE("", 1, 2,
                C<Poke>(), C<Fear>(), C<Friendship>()),

            TE("死亡之舞、吸引仇恨、根除（即使有费也不出，保留到下回合）", 2, 3,
                C<DanseMacabre>(), C<PullAggro>(), Hold<Eradicate>()),

            TE("钙化（附魔播种，打出时获得 1 费）、根除、违逆、洁净+（没费打不了）", 3, 3,
                new ScriptCard { Card = typeof(Calcify), EnchantSown = true }, C<Eradicate>(), C<Defy>(),
                C<Cleanse>(true)),

            TE("能量汲取（升级违逆和吸引仇恨）", 4, 3,
                C<Unleash>(), FreeFlatten(), C<DrainPower>()),

            TE("", 5, 3,
                C<Unleash>(), C<Defy>(true), C<Fear>()),

            TE("洁净+（烧大～抱抱塞的煤灰）、吸引仇恨+、根除（即使有费也不出，保留到下回合）", 6, 3,
                C<Cleanse>(true), C<PullAggro>(true), Hold<Eradicate>()),

            TE("能量汲取（升级恐惧和戳击）", 7, 3,
                C<Poke>(), C<Eradicate>(), FreeFlatten(), C<DrainPower>()),
        };
#endif

        return new BossScript
        {
            Turns = turns,
            LoopFrom = 5,     // 5～7 回合循环
            LoopLength = 3,
            // 这里**故意留空**：第三幕的升级一律由「能量汲取」负责（顺序写在
            // CharBossMonster.DrainUpgradeOrderAct3：115 = 违逆+恐惧 → 吸引仇恨+戳击 → 根除+重压 → 出击；
            // 113 及更早 = 违逆+吸引仇恨 → 恐惧+戳击 → 根除+重压 → 出击）。
            // 之前这里按循环自动升级根除/重压，会和能量汲取的顺序打架（升级被吃掉、能量汲取什么也不显示）。
            UpgradeByCycle = new List<Type[]>(),
        };
    }

    /// <summary>第三幕「根除骨」的卡组。</summary>
    public static List<Type> Deck() => new()
    {
        typeof(Poke), typeof(Fear), typeof(Friendship),
        typeof(DanseMacabre), typeof(PullAggro), typeof(Eradicate),
        typeof(Calcify), typeof(Defy), typeof(Cleanse),
        typeof(Unleash), typeof(Flatten), typeof(DrainPower),
    };

    /// <summary>遗物（涅奥的祝福由 CarriesNeowBlessing 自动带）。</summary>
    public static List<Type> Relics() => new()
    {
        typeof(BoundPhylactery),    // 缚魂命匣：召唤奥斯提
        typeof(Relics.NeowBlessing),   // 涅奥的祝福：所有 Boss 都是第 2 件（用户 2026-10-27 口径）
        typeof(Shuriken),           // 手里剑（用户订正：把金刚杵换成它）
        typeof(BiiigHug),           // 大～抱抱（洗牌塞煤灰）
        typeof(IceCream),           // 冰淇淋：多余能量留到下回合
        typeof(LoomingFruit),       // 布质果实：+31 最大生命值（所以 Hp 定义里不要再加）
        typeof(IvoryTile),          // 象牙麻将牌
    };

    private static BossTurn T(string note, int turnIndex, params ScriptCard[] cards)
        => new() { Note = string.IsNullOrWhiteSpace(note) ? string.Empty : $"{turnIndex}. {note}", Cards = new List<ScriptCard>(cards) };

    /// <summary>带**本回合能量**的回合（根除骨第 1 回合 2 费、之后每回合 3 费）。</summary>
    private static BossTurn TE(string note, int turnIndex, int energy, params ScriptCard[] cards)
        => new()
        {
            Note = string.IsNullOrWhiteSpace(note) ? string.Empty : $"{turnIndex}. {note}",
            Energy = energy,
            Cards = new List<ScriptCard>(cards),
        };

    private static ScriptCard C<T>(bool upgraded = false, string from = "deck")
        where T : MegaCrit.Sts2.Core.Models.CardModel
        => new() { Card = typeof(T), Upgraded = upgraded, From = from };

    /// <summary>「即使有费也不出，留在手里下回合照常出」。</summary>
    private static ScriptCard Hold<T>() where T : MegaCrit.Sts2.Core.Models.CardModel
        => new() { Card = typeof(T), HoldInstead = true };

    /// <summary>
    /// 「重压」（`Flatten`）**始终 0 费**（用户 2026-12-11：「重压始终为0费（这个你直接写死就行了）」）。
    /// `CostThisTurn` 改的是这一张实例的 `EnergyCost` ⇒ 卡面、意图、实际扣的能量三者一致。
    /// </summary>
    private static ScriptCard FreeFlatten()
        => new() { Card = typeof(Flatten), From = "deck", CostThisTurn = 0 };

    /// <summary>
    /// 「这一回合就是不打」：牌摆在她手里、压暗、也不产生意图（<see cref="ScriptCard.DisplayOnly"/>）。
    /// 目前只有 115 剧本第 4 回合的「洁净+」用它 —— 用户写的是「（不出）」而不是「保留在手」，
    /// 所以走展示而不是 <see cref="HoldInstead"/>（后者会把牌真的留到下一回合）。
    /// </summary>
    private static ScriptCard NoPlay<T>(bool upgraded = false) where T : MegaCrit.Sts2.Core.Models.CardModel
        => new() { Card = typeof(T), Upgraded = upgraded, From = "deck", DisplayOnly = true };
}
