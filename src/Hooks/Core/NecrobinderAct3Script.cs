using System;
using System.Collections.Generic;
using MegaCrit.Sts2.Core.Models.Cards;
using MegaCrit.Sts2.Core.Models.Relics;

namespace CharacterBosses.Core;

/// <summary>
/// 第三幕「**根除骨**」（亡灵契约师）的剧本与卡组 —— 用户设计。
///
/// ## 0.115 版剧本（★ 2026-12-11，只编译进 `STS2_115`）
/// 起因：0.115 把「恐惧」（`Fear`）从**攻击牌**改成了**技能牌**（0.113「1 费：7 伤 + 1 易伤」⇒
/// 0.115「1 费：不再造成伤害，改 2 层易伤，升级 3 层」）。用户最后的方案不是重排意图，而是
/// **把恐惧换成「飞溅 + 刺杀」**：
///   · 「飞溅」（`Splash`，1 费技能）原本随机印 3 张**别人的攻击牌** —— 这条路对我们 Boss
///     早被 `Patches/ScriptedCardGenerationPatch` 拦掉了（它还会滚 `Rng.CombatCardGeneration`，
///     联机两端会分叉）⇒ 她打出飞溅时什么都不会印出来；
///   · 「刺杀」（`Assassinate`）是 **0 费 10 伤（升级 13）+ 1 层易伤（升级 2）** 的攻击牌，
///     剧本把它当成"飞溅印出来的牌"摆在她手上 ⇒ 伤害与易伤一起回来了。
///   ⇒ 于是**回调**到 113 的剧本骨架，只改两个回合的意图：
///      1. 戳击、飞溅、刺杀、友谊
///      5. 出击、违逆、飞溅、刺杀
///   「能量汲取」升级顺序也回调成 <b>违逆+飞溅 → 吸引仇恨+戳击 → 根除+重压 → 出击+洁净</b>
///   （第 4 次「出击+洁净」保留；洁净从头到尾都是**未升级**的）。飞溅一旦升级，
///   印出来的刺杀也自动变升级版（见 `CharBossMonster.UpgradeDrainTargets`）。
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
/// 两种版本的共同点：血量、遗物、特殊效果「预借时间」不变；卡组只有一张差别（115 用「飞溅」替掉「恐惧」）。
/// 能量是**逐回合写死**的：第 1 回合 **2 费**、之后每回合 **3 费**（冰淇淋把多余的费带到下回合）。
/// </summary>
public static class NecrobinderAct3Script
{
    public static BossScript Build()
    {
#if STS2_115
        // ★ 2026-12-11（用户新方案：把「恐惧」换成「飞溅 + 刺杀」）：
        //   0.115 把恐惧从攻击牌改成了纯易伤技能牌（7 伤 + 1 易伤 ⇒ 只 2 层易伤），
        //   她这条剧本原本靠恐惧补伤害 + 补易伤 ⇒ 用户决定直接换牌而不是重排意图：
        //   「飞溅」印「刺杀」，而刺杀是 **0 费 10 伤（升级 13）+ 1 层易伤（升级 2）** 的攻击牌
        //   ⇒ 伤害和易伤一起回来了，还不用动其它回合。
        //   于是**回调**到 113 的剧本骨架，只改第 1、5 两个回合的意图。
        //
        // 费用（用户 2026-12-11 订正过我的错算）：
        //   · 第 1 回合 **2 费**，之后每回合 **3 费** —— 冰淇淋（IceCream）会把多余能量留到下回合；
        //   · 「重压」**始终 0 费** ⇒ 这里写死（CostThisTurn = 0，改的是这一张实例的 EnergyCost，
        //     所以卡面、意图、真正扣的能量三者一致）。
        //   · 飞溅原版会随机印 3 张**别人的攻击牌**（`CardFactory.GetDistinctForCombat` +
        //     `Rng.CombatCardGeneration`，联机还会两端分叉）—— 那条路已经被
        //     `Patches/ScriptedCardGenerationPatch.ShadowBossNoRandomCardPatch` 对整个 Boss 拦掉了，
        //     所以这里剧本自己把「刺杀」摆在手上，她也只打这一张。
        var turns = new List<BossTurn>
        {
            TE("戳击、飞溅、刺杀、友谊", 1, 2,
                C<Poke>(), C<Splash>(), Printed<Assassinate>(), C<Friendship>()),

            TE("死亡之舞、吸引仇恨、根除（保留在手，不出）", 2, 3,
                C<DanseMacabre>(), C<PullAggro>(), Hold<Eradicate>()),

            TE("钙化（附魔播种）、根除、违逆、洁净（不出）", 3, 3,
                new ScriptCard { Card = typeof(Calcify), EnchantSown = true }, C<Eradicate>(), C<Defy>(),
                NoPlay<Cleanse>()),

            TE("出击、重压（0 费）、能量汲取", 4, 3,
                C<Unleash>(), FreeFlatten(), C<DrainPower>()),

            TE("出击、违逆、飞溅、刺杀", 5, 3,
                C<Unleash>(), C<Defy>(), C<Splash>(), Printed<Assassinate>()),

            TE("洁净、吸引仇恨+、根除（保留在手，不出）", 6, 3,
                C<Cleanse>(), C<PullAggro>(true), Hold<Eradicate>()),

            TE("戳击、根除、重压（0 费）、能量汲取", 7, 3,
                C<Poke>(), C<Eradicate>(), FreeFlatten(), C<DrainPower>()),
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
            // CharBossMonster.DrainUpgradeOrderAct3：115 = 违逆+飞溅 → 吸引仇恨+戳击 → 根除+重压 → 出击+洁净；
            // 113 及更早 = 违逆+吸引仇恨 → 恐惧+戳击 → 根除+重压 → 出击）。
            // 之前这里按循环自动升级根除/重压，会和能量汲取的顺序打架（升级被吃掉、能量汲取什么也不显示）。
            UpgradeByCycle = new List<Type[]>(),
        };
    }

    /// <summary>
    /// 第三幕「根除骨」的卡组。
    /// 115 起「恐惧」换成「飞溅」（刺杀是飞溅印出来的，不在卡组里）。
    /// </summary>
    public static List<Type> Deck() => new()
    {
#if STS2_115
        typeof(Poke), typeof(Splash), typeof(Friendship),
#else
        typeof(Poke), typeof(Fear), typeof(Friendship),
#endif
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

    /// <summary>
    /// **某张牌印出来的牌**（<c>From = "generated"</c>）：剧本提前摆在手上，她照剧本打。
    /// 目前只有 115 的「刺杀」用它 —— 飞溅原版那种「随机印 3 张别人的攻击牌」已经被
    /// `Patches/ScriptedCardGenerationPatch` 对整个 Boss 拦掉了（那条路还会滚
    /// `Rng.CombatCardGeneration`，联机两端会分叉）。
    /// </summary>
    private static ScriptCard Printed<T>(bool upgraded = false) where T : MegaCrit.Sts2.Core.Models.CardModel
        => new() { Card = typeof(T), Upgraded = upgraded, From = "generated" };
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
