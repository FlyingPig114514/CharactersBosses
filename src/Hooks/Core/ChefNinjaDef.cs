using System;
using System.Collections.Generic;
using MegaCrit.Sts2.Core.Models;
using CharacterBosses.Monsters;

namespace CharacterBosses.Core;

/// <summary>
/// 第五只蕾忍 Boss：**厨忍**（`NINJA_CHEF`，第三幕）。
///
/// ★ v0.2.1382 起**本模组自己的实现**（native port 阶段 A，见 `docs/plans/ninja-native-port.md`）：
/// 数值 / 剧本 / 遗物 / 优先序全部逐条照作者（雨烟）的 `CharBossesChef` v0.1.0 源码搬过来
/// （原文在 `.tmp/chef-src/`，只读对照用），但**不再加载他的二进制**。
///
/// 为什么不能直接 `typeof(蕾忍的牌)`：蕾忍（`LexNinja2`）是**可选**的第三方角色模组，
/// 本模组编译期不能引用它 ⇒ 一律走 <see cref="NinjaTypes"/> 运行期按名解析。
/// 没装蕾忍时 <see cref="Def"/> 退回一份「空定义」，`BossKeys.RosterFor` 也不会把它排进候选池。
///
/// 作者给这只 Boss 的设定（逐条保留）：
/// <list type="bullet">
///   <item>血量 **500**（进阶 9 起 550，恐惧模式 600，已含遗物加的血上限）；</item>
///   <item>遗物 12 件 + 涅奥的祝福，顺序见 <see cref="OrderedRelicNames"/>；</item>
///   <item>专属机制「肯德基」：蕾忍进食（打出食物牌）时按牌获得对应增益（见 <c>ChefKfc.cs</c>）；</item>
///   <item>整场按写死的牌序出牌：T1~T11 逐张给定，**第 8 回合起 4 回合循环**；</item>
///   <item>「暗魂影术黑字斩」全场只出 3 次，第 4 次起换成「一字切」；</item>
///   <item>佛和神呐本场带**克隆**附魔、狂宴带**灵魂之力**附魔（剧本里标 `EnchantSouls`）。</item>
/// </list>
/// </summary>
/// <remarks>
/// 与那 4 只蕾忍（`CharBossesNinja` 附属）的分工：那 4 只目前仍是「宿主作者二进制」（阶段 B 再迁），
/// 所以本文件里的蕾克拉相关逻辑（`NinjaKela`）用的是「蕾忍系」判据（`CharBossesNinja` + `CharBossesChef`）。
/// </remarks>
public static class ChefNinjaDef
{
    public const string Key = "NINJA_CHEF";

    /// <summary>作者那一版的版本号（日志里报出来，方便对照）。</summary>
    public const string AuthorVersion = "0.1.0";

    /// <summary>★ v0.2.1389（用户）：厨忍血量**固定 650**
    /// （他带一堆加血上限的遗物（火龙果/草莓/梨子/芒果/布质果实/芙芳蘑菇…），
    /// 还有「狂宴」这张加血上限的牌；以前按作者写的 500 / 进阶 9 的 550 / 恐惧 600）。</summary>
    public const int FixedHp = 700;
    /// <summary>旧口径的基础血量（仅供 `Hp` 数组占位与日志对照）。</summary>
    public const int BaseHp = FixedHp;
    public const int AscendedHp = FixedHp;
    public const int DreadHp = FixedHp;
    public const int HighAscension = 9;

    /// <summary>肯德基遗物：第 1 回合开饭，之后每 3 回合一次（1、4、7、10…）。</summary>
    public const int KfcEveryTurns = 3;

    internal static bool KfcTurn(int turn) => turn >= 1 && (turn - 1) % KfcEveryTurns == 0;

    /// <summary>血量口径（作者原样）：恐惧模式优先，其次进阶 9，最后普通。</summary>
    public static int HpFor(CharBossMonster boss)
    {
        try
        {
            return FixedHp;        // ★ v0.2.1389：固定 650（不随进阶 / 恐惧变化）
        }
        catch { return FixedHp; }
    }

    private static int AscensionOf(CharBossMonster boss)
    {
        try { return boss.Shadow?.RunState?.AscensionLevel ?? 0; }
        catch { return 0; }
    }

    // ── 剧本用到的牌（短类名 → 运行期解析）────────────────────────────────
    internal const string CGodAndBuddha = "GodAndBuddha";
    internal const string CLeLiSu = "LeLiSu";
    internal const string CLizhi = "Lizhi";
    internal const string CSpicyChicken = "SpicyChicken";
    internal const string CColdCopper = "ColdCopper";
    internal const string CMengguBanana = "MengguBanana";
    internal const string CPenglaiCan = "PenglaiCan";
    internal const string CYeSuanMilk = "YeSuanMilk";
    internal const string CSaltyFish = "SaltyFish";
    internal const string CYiCut = "YiCut";
    internal const string CShakeShakeHands = "ShakeShakeHands";
    internal const string CDarknessCrawl = "DarknessCrawl";
    internal const string CGammaBlade = "GammaBlade";
    internal const string CDarkSoulCut = "DarkSoulCut";
    internal const string CSariraRevive = "SariraRevive";
    internal const string CManTooWeak = "ManTooWeak";
    internal const string CFeedingFrenzy = "FeedingFrenzy";
    internal const string CFeed = "Feed";        // 狂宴（**原版**牌）
    internal const string CDecay = "Decay";      // 腐朽（**原版**诅咒）

    /// <summary>剧本 / 卡组用到的牌短名（顺序 = 作者 `BuildDefinition` 里 Deck 的顺序）。</summary>
    internal static readonly string[] DeckCards =
    {
        CGodAndBuddha, CLeLiSu, CLizhi, CSpicyChicken, CColdCopper,
        CMengguBanana, CPenglaiCan, CYeSuanMilk, CSaltyFish,
        CYiCut, CShakeShakeHands, CDarknessCrawl, CGammaBlade,
        CDarkSoulCut, CSariraRevive, CManTooWeak,
        CFeed, CFeedingFrenzy, CDecay,
    };

    /// <summary>出牌优先序（作者原表：食物 0 费先，再佛和神呐，最后攻击；好荔枝压轴）。</summary>
    internal static readonly string[] PriorityCards =
    {
        CLeLiSu, CSpicyChicken, CColdCopper, CMengguBanana, CYeSuanMilk, CSaltyFish, CPenglaiCan,
        CFeedingFrenzy, CFeed, CManTooWeak, CGodAndBuddha, CYiCut, CDarkSoulCut, CGammaBlade,
        CShakeShakeHands, CDarknessCrawl, CLizhi,
    };

    /// <summary>遗物短名（作者的顺序；涅奥的祝福由框架挂，之后由 `ChefMechanics.ReorderRelics` 插到第二位）。</summary>
    internal static readonly string[] RelicNames =
    {
        "LotusBox", "DragonFruit", "Strawberry", "Pear", "Mango",
        "PaelsGrowth", "KFC", "FakeMango", "LeesWaffle", "LoomingFruit", "FragrantMushroom",
        "IceCream",
    };

    /// <summary>遗物在能力条上的**期望顺序**（含「涅奥的祝福」那一格；按类型名匹配）。</summary>
    internal static readonly string[] OrderedRelicNames =
    {
        "LotusBox", "Neow", "DragonFruit", "Strawberry", "Pear", "Mango",
        "PaelsGrowth", "KFC", "FakeMango", "LeesWaffle", "LoomingFruit", "FragrantMushroom",
        "IceCream",
    };

    // ── 定义本体 ────────────────────────────────────────────────────────────
    private static readonly Lazy<BossDefinition> _def = new(Build, isThreadSafe: true);

    /// <summary>厨忍的 Boss 定义（懒建：第一次用到时解析蕾忍类型）。</summary>
    public static BossDefinition Def => _def.Value;

    /// <summary>
    /// 把「蕾忍角色」的真实 `CharacterModel` 类型写回定义（没装蕾忍模组就保持占位符）。
    ///
    /// 为什么要单独一趟：定义是静态建的，那会儿蕾忍模组可能还没加载完（我们比它早）。
    /// 和观者 Boss 那套一模一样 —— 在**算立绘路径之前**当场解析一次，否则缓存下来的就是占位符的立绘。
    /// </summary>
    internal static void EnsureCharacterType()
    {
        try
        {
            if (Def.CharacterType != null && Def.CharacterType != BossDefs.PlaceholderCharacterType) return;
            var t = NinjaTypes.T("LexNinja2");
            if (t == null) return;
            Def.CharacterType = t;
            Logger.Log($"[CharBoss] 厨忍：角色类型已换成 {t.FullName}");
        }
        catch { /* 解析不了就按占位符走 */ }
    }

    private static BossDefinition Build()
    {
        var def = new BossDefinition
        {
            Key = Key,
            VisualScene = "ironclad",
            // 蕾忍角色模型（`LexNinja2.LexNinja2Code.Character.LexNinja2`）—— 没装就是占位，
            // 之后由 `NinjaFamily.EnsureCharacterType` 在算立绘路径之前换掉（同观者 Boss 那套）。
            CharacterType = NinjaTypes.T("LexNinja2") ?? BossDefs.PlaceholderCharacterType,
            // 血量真正由 NinjaChefBoss.MinInitialHp/MaxInitialHp（= HpFor）给，这里只是占位
            Hp = new[] { BaseHp, BaseHp, BaseHp, BaseHp },
            // ★ v0.2.1594：固定血量 —— 别让「角色模型的 StartingHp（548）」把 700 盖掉
            FixedHpOverride = FixedHp,
            // 涅奥的祝福 −1 能量上限 ⇒ 实战 2 费
            Energy = new[] { 3, 3, 3, 3 },
            HandSize = new[] { 7, 7, 7, 7 },
            CarriesNeowBlessing = true,
        };

        // 没装蕾忍模组 ⇒ 就停在这里（空卡组空遗物空剧本）。这只 Boss 也不会进候选池。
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
        // ★ v0.2.1590（用户 2026-12-23）：「在芒果？？？后面加一个**李家华夫饼？？？**（无实际效果）」
        //   —— 我们自己的冒牌货（和真货 LeesWaffle 是两件不同的遗物），紧跟 FakeMango 插进去。
        try
        {
            var fakeWaffle = typeof(CharacterBosses.Relics.ChefFakeWaffle);
            int at = def.Relics.FindIndex(t => t != null && t.Name.IndexOf("FakeMango", StringComparison.OrdinalIgnoreCase) >= 0);
            if (at >= 0) def.Relics.Insert(at + 1, fakeWaffle);
            else def.Relics.Add(fakeWaffle);
        }
        catch { /* 插不进去也不影响其它遗物 */ }

        foreach (var name in PriorityCards)
        {
            var t = NinjaTypes.Any(name);
            if (t != null) def.Priority.Add(t);
        }

        // 剧本与特殊效果：四幕都挂同一份（他只在第三幕的候选池里出现，
        // 但控制台 fight 是在「当前这一局所在的幕」开房 ⇒ 只写第三幕会取不到剧本）
        var script = BuildScript();
        for (int act = 0; act < def.ScriptByAct.Length; act++)
        {
            def.SpecialLocByAct[act] = "NINJA_CHEF_BOSS.special";
            def.SpecialPowerByAct[act] = typeof(Powers.ChefKfcPower);
            def.ScriptByAct[act] = script;
        }
        return def;
    }

    // ── 剧本（逐字照作者的 BuildScript：T1~T11，第 8 回合起 4 回合循环）──
    private static BossScript BuildScript()
    {
        var script = new BossScript { LoopFrom = 8, LoopLength = 4 };

        BossTurn FeedTurn(string note, ScriptCard? head, ScriptCard? tail) => Turn(note,
            head, C(CGodAndBuddha, true), C(CYeSuanMilk), Souls(CFeed),
            C(CLeLiSu), C(CColdCopper), tail, C(CShakeShakeHands, true));

        script.Turns.Add(Turn("T1 开饭",
            C(CLeLiSu), C(CGodAndBuddha, true), C(CPenglaiCan), C(CSariraRevive), C(CYiCut),
            C(CShakeShakeHands, true), C(CDarknessCrawl, true), Hold(CDecay)));

        script.Turns.Add(Turn("T2 狂宴",
            C(CGodAndBuddha, true), C(CColdCopper), Souls(CFeed), C(CMengguBanana), C(CMengguBanana),
            C(CGodAndBuddha, true), C(CLeLiSu), C(CGodAndBuddha, true), C(CYeSuanMilk), C(CGammaBlade)));

        script.Turns.Add(Turn("T3 三连佛和神呐",
            C(CManTooWeak), C(CFeedingFrenzy), C(CGodAndBuddha, true), C(CSaltyFish),
            C(CGodAndBuddha, true), C(CMengguBanana)));

        script.Turns.Add(Turn("T4 黑字斩",
            C(CSpicyChicken), C(CGodAndBuddha, true), C(CGodAndBuddha, true), C(CColdCopper),
            C(CDarkSoulCut), C(CLizhi)));

        script.Turns.Add(Turn("T5 酸奶油",
            C(CFeedingFrenzy), C(CGodAndBuddha, true), C(CYeSuanMilk), C(CDarknessCrawl, true)));

        script.Turns.Add(Turn("T6 一字切",
            C(CGodAndBuddha, true), C(CGodAndBuddha, true), C(CColdCopper),
            C(CYiCut), C(CSaltyFish), C(CYiCut)));

        script.Turns.Add(FeedTurn("T7 再开饭", C(CColdCopper), C(CYiCut)));

        script.Turns.Add(Turn("T8 黑字斩",
            C(CSpicyChicken), C(CGodAndBuddha, true), C(CGodAndBuddha, true), C(CYeSuanMilk),
            C(CDarkSoulCut), C(CLizhi)));

        script.Turns.Add(Turn("T9 辣翅",
            C(CFeedingFrenzy), C(CGodAndBuddha, true), C(CSpicyChicken), C(CYiCut)));

        script.Turns.Add(Turn("T10 伽马刀",
            C(CGodAndBuddha, true), C(CGodAndBuddha, true), C(CColdCopper),
            C(CGammaBlade), C(CMengguBanana)));

        script.Turns.Add(FeedTurn("T11 再开饭", C(CSpicyChicken), C(CDarknessCrawl, true)));

        return script;
    }

    private static BossTurn Turn(string note, params ScriptCard?[] cards)
    {
        var list = new List<ScriptCard>();
        foreach (var c in cards) if (c != null) list.Add(c);
        return new BossTurn { Note = note, Cards = list };
    }

    /// <summary>要打出的牌（解析不到就返回 null ⇒ 这一格剔掉，不让整场崩）。</summary>
    private static ScriptCard? C(string name, bool upgraded = false)
    {
        var t = NinjaTypes.Any(name);
        if (t == null) return null;
        return new ScriptCard { Card = t, Upgraded = upgraded };
    }

    /// <summary>附魔「灵魂之力」的那张（狂宴用）。</summary>
    private static ScriptCard? Souls(string name)
    {
        var t = NinjaTypes.Any(name);
        if (t == null) return null;
        return new ScriptCard { Card = t, EnchantSouls = true };
    }

    /// <summary>只在手里亮着、不打的牌（作者的 `Hold&lt;T&gt;`）。</summary>
    private static ScriptCard? Hold(string name)
    {
        var t = NinjaTypes.Any(name);
        if (t == null) return null;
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
