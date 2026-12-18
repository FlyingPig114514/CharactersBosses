using System;
using System.Collections.Generic;
using MegaCrit.Sts2.Core.Models;
using CharacterBosses.Monsters;

namespace CharacterBosses.Core;

/// <summary>
/// 第二只蕾忍 Boss：**手忍**（`NINJA_HAND`，第二幕）—— v0.2.1385 起**本模组自己的实现**
/// （native port 阶段 B-3，见 `docs/plans/ninja-native-port.md`）。
///
/// 数值 / 剧本 / 遗物 / 优先序照作者（雨烟）`CharBossesNinja` v0.10.22 原样：
/// <list type="bullet">
///   <item>11 回合剧本、第 7 回合起 5 回合循环；</item>
///   <item>遗物：藕盒 / 毒素之蛋 / 佩尔之肉 / 闪亮口红（+ 涅奥的祝福）
///         —— ★ v0.2.1398（用户 2026-12-18）**去掉了冻结之蛋与火焰之蛋**；</item>
///   <item>能量 3、手牌 5（★ v0.2.1398：**第 1、2 回合是 2 费**）；血量走**涅奥口径**：68 + 120 + 180 = **368**
///         （作者的 213 / 进阶 9 的 223 不再生效）。</item>
/// </list>
///
/// 专属机制「**得到所有手**」在 <see cref="LexHandNinjaMechanics"/>（每 10 张手系忍术偷 1 张；
/// 累计 50 伤害 / 50 灾厄后还牌）；恐惧模式的支配（玩家回合开始手牌塞 1 张蚊子手）暂时借用附属那只。
/// </summary>
public static class LexHandNinjaDef
{
    public const string Key = "NINJA_HAND";

    public const int CharacterBaseHp = 68;

    // ── 剧本 / 卡组 / 遗物 / 优先序（短名，运行期解析）────────────────────
    internal const string CStrikeNinja = "StrikeNinja";
    internal const string CDefendNinja = "DefendNinja";
    internal const string CShakeShakeHands = "ShakeShakeHands";
    internal const string CDarknessCrawl = "DarknessCrawl";
    internal const string CPlasmaHand = "PlasmaHand";
    internal const string CMummyMummy = "MummyMummy";
    internal const string CGammaBlade = "GammaBlade";
    internal const string CManTooWeak = "ManTooWeak";
    internal const string CSandDefendHand = "SandDefendHand";
    internal const string CNuclearDragon = "NuclearDragon";
    internal const string CPowerJesus = "PowerJesus";
    internal const string CYiCut = "YiCut";
    internal const string CSwallowSteps = "SwallowSteps";
    internal const string CMonkHand = "MonkHand";
    /// <summary>
    /// ★★ v0.2.1408（用户 2026-12-18：「削弱，将伽马伽马刀换成奥义升龙（第五回合不打，因为没费。第九回合正常打）」）：
    /// **奥义升龙** `OiShengLong` —— 1 费攻击牌，造成 9 点伤害（升级 12）、获得 1 点蕾克拉（升级 2），
    /// 且带 `Hand` 关键字（**手系忍术** ⇒ 也计入「得到所有手」的 10 张）。
    /// </summary>
    internal const string COiShengLong = "OiShengLong";
    /// <summary>「受伤」= 原版状态牌 <c>Injury</c>（打不出，只能摆在手里）。用户 2026-12-18 加进第 6 / 11 回合。</summary>
    internal const string CInjury = "Injury";

    internal static readonly string[] DeckCards =
    {
        CStrikeNinja, CStrikeNinja, CDefendNinja, CDefendNinja, CShakeShakeHands, CDarknessCrawl,
        CPlasmaHand, CMummyMummy, COiShengLong, CManTooWeak, CSandDefendHand, CNuclearDragon,
        CPowerJesus, CYiCut, CSwallowSteps, CMonkHand,
    };

    internal static readonly string[] RelicNames =
    {
        // ★ v0.2.1398（用户 2026-12-18：「移除其冻结之蛋」「移除其火焰之蛋」）：
        //   冻结之蛋（FrozenEgg，把能力牌升级）与火焰之蛋（MoltenEgg，把攻击牌升级）都去掉了
        //   ⇒ 现役遗物：藕盒 / 毒素之蛋 / 佩尔之肉 / 闪亮口红（+ 涅奥的祝福）。
        "LotusBox", "ToxicEgg", "PaelsFlesh", "SparklingRouge",
    };

    internal static readonly string[] PriorityCards =
    {
        // ★ v0.2.1408：伽马伽马刀换成奥义升龙（0 费先 → 叠 buff → 攻击 → 防御）
        CShakeShakeHands, CDarknessCrawl, CPlasmaHand, CSandDefendHand, CPowerJesus, COiShengLong,
        CYiCut, CSwallowSteps, CMonkHand, CStrikeNinja, CDefendNinja,
    };

    /// <summary>
    /// 手忍回合开始会被我们「补升级」的牌（作者 `UpgradeHandNinjaHand` 那张表）。
    ///
    /// ★ v0.2.1398（用户 2026-12-18）：「降级 啊木乃伊啊木乃伊、好男人也没的身手」+
    ///   「降级 一字切和罗汉手」+ 第 5 回合的伽马伽马刀也不再是升级版
    ///   ⇒ 这 5 张从表里去掉（**这张表会在每回合开头把手里这些牌补成升级版**，不去掉的话
    ///   剧本里写「未升级」也会被它当场升回去）。
    /// </summary>
    internal static readonly string[] HandUpgradeEntries =
    {
        "SHAKE", "DARKNESS_CRAWL", "PLASMA_HAND", "SAND_DEFEND_HAND", "NUCLEAR_DRAGON",
    };

    private static readonly Lazy<BossDefinition> _def = new(Build, isThreadSafe: true);

    public static BossDefinition Def => _def.Value;

    internal static void EnsureCharacterType()
    {
        try
        {
            if (Def.CharacterType != null && Def.CharacterType != BossDefs.PlaceholderCharacterType) return;
            var t = NinjaTypes.T("LexNinja2");
            if (t == null) return;
            Def.CharacterType = t;
            Logger.Log($"[CharBoss] 手忍：角色类型已换成 {t.FullName}");
        }
        catch { /* 解析不了就按占位符走 */ }
    }

    private static BossDefinition Build()
    {
        var def = new BossDefinition
        {
            Key = Key,
            VisualScene = "ironclad",
            CharacterType = NinjaTypes.T("LexNinja2") ?? BossDefs.PlaceholderCharacterType,
            Hp = new[] { CharacterBaseHp, CharacterBaseHp, CharacterBaseHp, CharacterBaseHp },
            Energy = new[] { 3, 3, 3, 3 },
            HandSize = new[] { 5, 5, 5, 5 },
            CarriesNeowBlessing = true,
        };
        if (!NinjaTypes.Available) return def;

        foreach (var name in DeckCards)
        {
            var t = NinjaTypes.Any(name);
            if (t == null) { NinjaTypes.NoteMissing("牌 " + name); continue; }
            def.Deck.Add(t);
        }
        foreach (var name in RelicNames)
        {
            var t = NinjaTypes.Any(name);
            if (t == null) { NinjaTypes.NoteMissing("遗物 " + name); continue; }
            def.Relics.Add(t);
        }
        foreach (var name in PriorityCards)
        {
            var t = NinjaTypes.Any(name);
            if (t != null) def.Priority.Add(t);
        }

        // ★★ v0.2.1399（用户 2026-12-18）：「**进阶 8 改为升级啊木乃伊并获得永冻冰晶**」
        //   作者原版这两个表都是空的 ⇒ 现在是**用户新加的**。
        // ★★ v0.2.1408（用户 2026-12-18）：
        //   「**进阶 8 改为升级啊木乃伊啊木乃伊和获得死神的手**」+「**进阶 9 有增强吗？没有的话改成升级罗汉手和奥义升龙**」
        //     · 进阶 8 = 升级「啊木乃伊啊木乃伊」（`MummyMummy`，能力牌：花费蕾克拉时获得格挡）
        //       + 额外遗物 **「死神的手」**（`ReaperHand`，蕾忍模组的遗物：打出**手系忍术**牌时召唤 N）
        //       —— 以前那件是「永冻冰晶」（`Permafrost`），换掉；
        //     · 进阶 9 = 升级「罗汉手」（`MonkHand`：忍术格挡 6 → 9）+ 升级「奥义升龙」（`OiShengLong`：9 伤→12、蕾克拉 1→2）。
        //       （进阶 9 以前**没有任何提升** —— 用户这一问就是冲它来的。）
        var mummy = NinjaTypes.Any(CMummyMummy);
        if (mummy != null) def.AscensionUpgrades.Add((8, mummy));
        var reaperHand = NinjaTypes.Any("ReaperHand");
        if (reaperHand != null) def.AscensionRelics.Add((8, reaperHand));
        else NinjaTypes.NoteMissing("遗物 ReaperHand（死神的手）");
        var monkAsc9 = NinjaTypes.Any(CMonkHand);
        if (monkAsc9 != null) def.AscensionUpgrades.Add((9, monkAsc9));
        var shengLongAsc9 = NinjaTypes.Any(COiShengLong);
        if (shengLongAsc9 != null) def.AscensionUpgrades.Add((9, shengLongAsc9));

        var script = BuildScript();
        for (int act = 0; act < def.ScriptByAct.Length; act++)
        {
            def.SpecialLocByAct[act] = "NINJA_HAND_BOSS.special";
            def.SpecialPowerByAct[act] = typeof(Powers.AllHandsPower);
            def.ScriptByAct[act] = script;
        }
        return def;
    }

    // ── 剧本：11 回合、循环 7~11（作者原样 + 用户 2026-12-18 的一批改动）──────
    private static BossScript BuildScript()
    {
        var turns = new List<BossTurn>();

        // ★ v0.2.1398（用户 2026-12-18）：**第 1、2 回合是 2 费**（涅奥的祝福 −1 ⇒ 3−1=2），
        //   之前写死成 3 ⇒ 暗秽爬行（X 费）会吃掉 3 点而不是 2 点、蕾克拉也多算了 1。
        turns.Add(Turn("T1 握手+暗秽", 2, P(CShakeShakeHands, true), P(CDarknessCrawl, true), Hold(CDefendNinja)));
        // ★ v0.2.1400（用户 2026-12-18）：「第 2 回合改为 啊木乃伊啊木乃伊、罗汉手、防御（不出）」
        turns.Add(Turn("T2 木乃伊+罗汉手", 2, P(CMummyMummy), P(CMonkHand), Hold(CDefendNinja)));
        turns.Add(Turn("T3 身手+防御", P(CManTooWeak), P(CDefendNinja), Hold(CStrikeNinja)));
        // ★ v0.2.1398：第 4 回合改成 核子炎龙+ / 离子手+ / 打击 / 一字切 / 防御（防御没费）
        //   ⚠ 能量写 **2**：一字切是 **0 费**牌（2 点蕾克拉的忍术）⇒ 核子炎龙+(0) + 离子手+(1) + 打击(1) + 一字切(0) = 2，
        //     防御（1 费）正好打不出来 —— 和用户的「防御（没费）」一致（写 3 的话防御就打得出去了）。
        turns.Add(Turn("T4 炎龙+离子+打击一字切", 2,
            P(CNuclearDragon, true), P(CPlasmaHand, true), P(CStrikeNinja), P(CYiCut), P(CDefendNinja)));
        // ★ v0.2.1398：第 5 回合改成 神力大耶稣 / 伽马伽马刀 / 打击（没费）。
        // ★★ v0.2.1408（用户 2026-12-18：「削弱，将伽马伽马刀换成奥义升龙（**第五回合不打，因为没费**）」）：
        //   伽马伽马刀（科学忍具，实付 0）换成 **奥义升龙**（1 费攻击牌：9 伤 + 1 蕾克拉，带 `Hand` 关键字）。
        //   这一回合 3 点能量全被「神力大耶稣」（3 费）吃掉 ⇒ 奥义升龙（1 费）和打击（1 费）**都打不出**，
        //   正合用户口径。
        turns.Add(Turn("T5 神力大耶稣", P(CPowerJesus), P(COiShengLong), P(CStrikeNinja)));
        // ★ v0.2.1398：第 6 回合改成 沙防掩意手+ / 罗汉手 / 打击
        // ★ v0.2.1400（用户 2026-12-18）：「第 6 回合改为 打击、打击、沙防掩意手+」
        // ★ v0.2.1401（用户 2026-12-18）：「第六回合的第二张打击换成受伤」——「受伤」= 原版状态牌 `Injury`
        //   （打不出；`NinjaTypes.Any("Injury")` 走原版优先，能找到）。多出来那张打击留在手牌里不出。
        turns.Add(Turn("T6 打击+受伤+沙防", P(CStrikeNinja), P(CInjury), P(CSandDefendHand, true)));
        turns.Add(Turn("T7 蓄能", P(CShakeShakeHands, true), P(CDarknessCrawl, true), Hold(CStrikeNinja)));
        // ★ v0.2.1399（用户 2026-12-18）：「第八回合改成 打击、一字切、防御」
        turns.Add(Turn("T8 打击+一字切+防御", P(CStrikeNinja), P(CYiCut), P(CDefendNinja)));
        // ★ v0.2.1399：「第九回合改为 伽马伽马刀、防御、防御」（原本那张摆手里不出的防御也不再留着）
        // ★★ v0.2.1408（用户 2026-12-18：「…**第九回合正常打**」）：伽马伽马刀换成 **奥义升龙**，
        //   照卡面 1 费打出去：奥义升龙(1) + 防御(1) + 防御(1) = 3 点能量，正好装得下。
        turns.Add(Turn("T9 奥义升龙+防御", P(COiShengLong), P(CDefendNinja), P(CDefendNinja)));
        // ★ v0.2.1399（用户 2026-12-18）：「第 10 回合改成和第 6 回合一样」
        // ★ v0.2.1401（用户 2026-12-18）：「第 10 回合改为 沙防掩意手+、防御、防御」
        turns.Add(Turn("T10 沙防+防御+防御", P(CSandDefendHand, true), P(CDefendNinja), P(CDefendNinja)));
        // ★ v0.2.1401（用户 2026-12-18）：「第 11 回合改为 罗汉手、打击、受伤（不出）」
        //   受伤（`Injury`，状态牌）本来就打不出 ⇒ 它天然是「不出」那张。
        turns.Add(Turn("T11 罗汉+打击+受伤", P(CMonkHand), P(CStrikeNinja), P(CInjury)));

        return new BossScript { Turns = turns, LoopFrom = 7, LoopLength = 5 };
    }

    private static BossTurn Turn(string note, params ScriptCard?[] cards)
    {
        var list = new List<ScriptCard>();
        foreach (var c in cards) if (c != null) list.Add(c);
        return new BossTurn { Note = note, Cards = list };
    }

    /// <summary>带显式能量的回合（0 = 不覆盖，按该幕默认能量走）。`BossTurn.Energy` 是 init-only ⇒ 只能建新对象。</summary>
    private static BossTurn Turn(string note, int energy, params ScriptCard?[] cards)
    {
        var list = new List<ScriptCard>();
        foreach (var c in cards) if (c != null) list.Add(c);
        return new BossTurn { Note = note, Cards = list, Energy = energy };
    }

    private static ScriptCard? P(string name, bool upgraded = false)
    {
        var t = NinjaTypes.Any(name);
        if (t == null) { NinjaTypes.NoteMissing("牌 " + name); return null; }
        return new ScriptCard { Card = t, Upgraded = upgraded };
    }

    /// <summary>**0 费**打出（`CostThisTurn = 0` 改的是这一张实例的 `EnergyCost` ⇒ 卡面 / 意图 / 实扣一致）。</summary>
    private static ScriptCard? Free(string name)
    {
        var t = NinjaTypes.Any(name);
        if (t == null) { NinjaTypes.NoteMissing("牌 " + name); return null; }
        return new ScriptCard { Card = t, CostThisTurn = 0 };
    }

    /// <summary>摆手里不出（作者的 `Hold&lt;T&gt;`）。</summary>
    private static ScriptCard? Hold(string name)
    {
        var t = NinjaTypes.Any(name);
        if (t == null) { NinjaTypes.NoteMissing("牌 " + name); return null; }
        return new ScriptCard
        {
            Card = t,
            NotDrawn = true,
            DisplayOnly = true,
            WouldPlayIfEnergy = false,
            ReasonOverride = "no_energy",
        };
    }
}
