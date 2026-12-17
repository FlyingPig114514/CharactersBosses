using System;
using System.Collections.Generic;
using MegaCrit.Sts2.Core.Models;
using CharacterBosses.Monsters;

namespace CharacterBosses.Core;

/// <summary>
/// 第二只蕾忍 Boss：**手忍**（`LEXNINJA_HAND`，第二幕）—— v0.2.1385 起**本模组自己的实现**
/// （native port 阶段 B-3，见 `docs/plans/ninja-native-port.md`）。
///
/// 数值 / 剧本 / 遗物 / 优先序照作者（雨烟）`CharBossesNinja` v0.10.22 原样：
/// <list type="bullet">
///   <item>11 回合剧本、第 7 回合起 5 回合循环；</item>
///   <item>遗物：藕盒 / 毒素之蛋 / 冻结之蛋 / 熔火之蛋 / 佩尔之肉 / 闪亮口红（+ 涅奥的祝福）；</item>
///   <item>能量 3、手牌 5；血量走**涅奥口径**：68 + 120 + 180 = **368**（作者的 213 / 进阶 9 的 223 不再生效）。</item>
/// </list>
///
/// 专属机制「**得到所有手**」在 <see cref="LexHandNinjaMechanics"/>（每 10 张手系忍术偷 1 张；
/// 累计 50 伤害 / 50 灾厄后还牌）；恐惧模式的支配（玩家回合开始手牌塞 1 张蚊子手）暂时借用附属那只。
/// </summary>
public static class LexHandNinjaDef
{
    public const string Key = "LEXNINJA_HAND";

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

    internal static readonly string[] DeckCards =
    {
        CStrikeNinja, CStrikeNinja, CDefendNinja, CDefendNinja, CShakeShakeHands, CDarknessCrawl,
        CPlasmaHand, CMummyMummy, CGammaBlade, CManTooWeak, CSandDefendHand, CNuclearDragon,
        CPowerJesus, CYiCut, CSwallowSteps, CMonkHand,
    };

    internal static readonly string[] RelicNames =
    {
        "LotusBox", "ToxicEgg", "FrozenEgg", "MoltenEgg", "PaelsFlesh", "SparklingRouge",
    };

    internal static readonly string[] PriorityCards =
    {
        CShakeShakeHands, CDarknessCrawl, CPlasmaHand, CSandDefendHand, CPowerJesus, CGammaBlade,
        CYiCut, CSwallowSteps, CMonkHand, CStrikeNinja, CDefendNinja,
    };

    /// <summary>手忍回合开始会被我们「补升级」的牌（作者 `UpgradeHandNinjaHand` 那张表）。</summary>
    internal static readonly string[] HandUpgradeEntries =
    {
        "SHAKE", "DARKNESS_CRAWL", "MUMMY", "PLASMA_HAND", "GAMMA_BLADE", "MAN_TOO_WEAK",
        "SAND_DEFEND_HAND", "NUCLEAR_DRAGON", "YI_CUT", "MONK_HAND",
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

        var script = BuildScript();
        for (int act = 0; act < def.ScriptByAct.Length; act++)
        {
            def.SpecialLocByAct[act] = "HAND_NINJA_BOSS.special";
            def.SpecialPowerByAct[act] = typeof(Powers.AllHandsPower);
            def.ScriptByAct[act] = script;
        }
        return def;
    }

    // ── 剧本：11 回合、循环 7~11（作者原样）────────────────────────────────
    private static BossScript BuildScript()
    {
        var turns = new List<BossTurn>();

        turns.Add(Turn("T1 握手+暗秽", P(CShakeShakeHands, true), P(CDarknessCrawl, true), Hold(CDefendNinja)));
        turns.Add(Turn("T2 木乃伊+打击", P(CMummyMummy, true), P(CStrikeNinja), Hold(CDefendNinja)));
        turns.Add(Turn("T3 身手+防御", P(CManTooWeak, true), P(CDefendNinja), Hold(CStrikeNinja)));
        turns.Add(Turn("T4 炎龙+一字切+寒泥+打击防御",
            P(CNuclearDragon, true), P(CYiCut, true), P(CSwallowSteps, true), P(CStrikeNinja), P(CDefendNinja)));
        turns.Add(Turn("T5 神力大耶稣", P(CPowerJesus), Hold(CStrikeNinja), Hold(CDefendNinja)));
        turns.Add(Turn("T6 离子+防御打击", P(CPlasmaHand, true), P(CDefendNinja), P(CStrikeNinja)));
        turns.Add(Turn("T7 蓄能", P(CShakeShakeHands, true), P(CDarknessCrawl, true), Hold(CStrikeNinja)));
        turns.Add(Turn("T8 一字切+伽马+防御", P(CYiCut, true), P(CGammaBlade, true), P(CDefendNinja)));
        turns.Add(Turn("T9 防御打击", P(CDefendNinja), P(CStrikeNinja), Hold(CDefendNinja)));
        turns.Add(Turn("T10 罗汉+沙防+打击", P(CMonkHand, true), P(CSandDefendHand, true), P(CStrikeNinja)));
        turns.Add(Turn("T11 守", P(CStrikeNinja), P(CDefendNinja), P(CDefendNinja)));

        return new BossScript { Turns = turns, LoopFrom = 7, LoopLength = 5 };
    }

    private static BossTurn Turn(string note, params ScriptCard?[] cards)
    {
        var list = new List<ScriptCard>();
        foreach (var c in cards) if (c != null) list.Add(c);
        return new BossTurn { Note = note, Cards = list };
    }

    private static ScriptCard? P(string name, bool upgraded = false)
    {
        var t = NinjaTypes.Any(name);
        if (t == null) { NinjaTypes.NoteMissing("牌 " + name); return null; }
        return new ScriptCard { Card = t, Upgraded = upgraded };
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
