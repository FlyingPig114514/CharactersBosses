using System;
using System.Collections.Generic;
using MegaCrit.Sts2.Core.Models;
using CharacterBosses.Monsters;

namespace CharacterBosses.Core;

/// <summary>
/// 第一只蕾忍 Boss：**刀忍**（`LEXNINJA_BLADE`，第一幕）。
///
/// ★ v0.2.1383 起**本模组自己的实现**（native port 阶段 B-1，见 `docs/plans/ninja-native-port.md`）。
/// 数值 / 剧本 / 遗物 / 优先序 = 作者（雨烟）`CharBossesNinja` v0.10.22 的原版**加上我们之前的那些改造**：
/// <list type="bullet">
///   <item>剧本：**12 回合、第 8 回合起 5 回合循环**（用户 2026-12-17 第二轮口述的重排 —— 原来 11 回合循环 7~11）；</item>
///   <item>握握手 / 暗秽爬行 / 人民收米术 保持**未升级**；</item>
///   <item>遗物：去「熔岩灯 / 永恒羽毛」，加「永冻冰晶」⇒ 藕盒 / 餐券 / 永冻冰晶（+ 涅奥的祝福）；</item>
///   <item>进阶 8 = 升级「暗秽爬行」＋ 遗物「护喉甲」；进阶 9 = 升级「岚刀一直切」＋ 所有「岚刀」一起升级；</item>
///   <item>血量走**涅奥口径**：角色基础 68 + 涅奥的祝福 120 = **188**（作者的 144 / 进阶 9 的 166 不再生效）。</item>
/// </list>
///
/// ⚠ 类名带 `Lex` 前缀是为了**和还在加载的附属共存**：附属的 `BladeNinjaBoss` 仍然占着
///   模型 id `MONSTER.BLADE_NINJA_BOSS`，我们这只叫 `BladeNinjaBoss`（id 带 LEX_ 前缀）⇒ 不会撞车。
///   阶段 C 删掉附属之后可以把名字改回去（id 也就回到作者那套）。
///
/// 蕾忍的牌 / 遗物 / 角色类型全是**可选模组 LexNinja2** 的 ⇒ 一律走 <see cref="NinjaTypes"/> 运行期按名解析；
/// 没装蕾忍时定义退回空壳，`BossKeys.RosterFor` 也不会把它排进候选池。
/// </summary>
public static class LexBladeNinjaDef
{
    public const string Key = "LEXNINJA_BLADE";

    /// <summary>角色基础血量（蕾忍 `LexNinja2` 角色 `StartingHp`）—— 涅奥口径的起点。</summary>
    public const int CharacterBaseHp = 68;

    // ── 剧本 / 卡组 / 遗物 / 优先序（短名，运行期解析）────────────────────
    internal const string CStrikeNinja = "StrikeNinja";
    internal const string CDefendNinja = "DefendNinja";
    internal const string CShakeShakeHands = "ShakeShakeHands";
    internal const string CDarknessCrawl = "DarknessCrawl";
    internal const string CGetPeopleTax = "GetPeopleTax";
    internal const string CLanBladeCutting = "LanBladeCutting";
    internal const string CSharpenToKill = "SharpenToKill";
    internal const string CYiCut = "YiCut";
    internal const string CHeavenCross = "HeavenCross";
    internal const string CLanBlade = "LanBlade";
    internal const string CWePeace = "WePeace";
    internal const string CGreed = "Greed";              // 贪婪（诅咒，原版）
    internal const string CHandOfGreed = "HandOfGreed";  // 贪婪之手（原版）
    internal const string CRestlessness = "Restlessness";// 心神不宁（原版）
    internal const string CPoorSleep = "PoorSleep";      // 睡眠不佳（原版）

    /// <summary>卡组（作者原样：3 打击 / 2 防御 / 7 张牌）。</summary>
    internal static readonly string[] DeckCards =
    {
        CStrikeNinja, CStrikeNinja, CStrikeNinja, CDefendNinja, CDefendNinja,
        CShakeShakeHands, CDarknessCrawl, CGetPeopleTax, CLanBladeCutting, CSharpenToKill, CYiCut, CHeavenCross,
    };

    /// <summary>遗物（改造后：去 熔岩灯 / 永恒羽毛、加 永冻冰晶）。</summary>
    internal static readonly string[] RelicNames = { "LotusBox", "MealTicket", "Permafrost" };

    /// <summary>出牌优先序（作者原表）。</summary>
    internal static readonly string[] PriorityCards =
    {
        CDarknessCrawl, CShakeShakeHands, CGetPeopleTax, CLanBladeCutting, CSharpenToKill,
        CYiCut, CHeavenCross, CLanBlade, CStrikeNinja, CDefendNinja,
    };

    // ── 定义本体 ────────────────────────────────────────────────────────────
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
            Logger.Log($"[CharBoss] 刀忍：角色类型已换成 {t.FullName}");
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
            // 血量的「角色基础」这一格：涅奥口径读的就是它（+ 涅奥的祝福 120 = 188）
            Hp = new[] { CharacterBaseHp, CharacterBaseHp, CharacterBaseHp, CharacterBaseHp },
            Energy = new[] { 3, 3, 3, 3 },      // 涅奥的祝福 −1 ⇒ 实战 2 费
            HandSize = new[] { 5, 5, 5, 5 },
            CarriesNeowBlessing = true,
        };

        if (!NinjaTypes.Available) return def;      // 没装蕾忍 ⇒ 空壳（也不进候选池）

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

        // 进阶：8 = 升级 暗秽爬行 + 遗物 护喉甲；9 = 升级 岚刀一直切 / 附赠「岚刀」一起升级
        var darkness = NinjaTypes.Any(CDarknessCrawl);
        if (darkness != null) def.AscensionUpgrades.Add((8, darkness));
        var cutting = NinjaTypes.Any(CLanBladeCutting);
        if (cutting != null) def.AscensionUpgrades.Add((9, cutting));
        var blade = NinjaTypes.Any(CLanBlade);
        if (blade != null) def.AscensionUpgrades.Add((9, blade));
        var gorget = NinjaTypes.Any("Gorget");
        if (gorget != null) def.AscensionRelics.Add((8, gorget));

        // 剧本 + 特殊效果：四幕都挂同一份（幕已钉死第一幕，这里只为控制台 / 保险）
        var script = BuildScript();
        for (int act = 0; act < def.ScriptByAct.Length; act++)
        {
            def.SpecialLocByAct[act] = "BLADE_NINJA_BOSS.special";
            def.SpecialPowerByAct[act] = typeof(Powers.NoRetaliationPower);
            def.ScriptByAct[act] = script;
        }
        return def;
    }

    // ── 剧本：12 回合、循环 8~12（用户 2026-12-17 第二轮口述的定稿）───────
    private static BossScript BuildScript()
    {
        var turns = new List<BossTurn>();

        // T1 握握手 → 暗秽爬行（都**未升级**）｜摆手里：防御
        turns.Add(Turn("T1 握手+暗秽", P(CShakeShakeHands), P(CDarknessCrawl), H(CDefendNinja)));
        // T2 岚刀一直切 → 磨刀我杀他去 → 岚刀 ×2｜摆手里：防御
        turns.Add(Turn("T2 岚刀一直切+磨刀", P(CLanBladeCutting), P(CSharpenToKill), Pr(CLanBlade), Pr(CLanBlade), H(CDefendNinja)));
        // T3 「我们谁也别还手」（印一张，由 `NinjaMuCompat` 改成给她 2 层无实体）｜摆手里：心神不宁 / 睡眠不佳
        turns.Add(Turn("T3 我们谁也别还手", Pr(CWePeace), H(CRestlessness), H(CPoorSleep)));
        // T4 人民收米术（未升级）｜摆手里：贪婪、贪婪之手、心神不宁、睡眠不佳
        turns.Add(Turn("T4 收米", P(CGetPeopleTax), H(CGreed), H(CHandOfGreed), H(CRestlessness), H(CPoorSleep)));
        // T5 打击 → 防御｜摆手里：心神不宁、睡眠不佳、打击
        turns.Add(Turn("T5 打击+防御", P(CStrikeNinja), P(CDefendNinja), H(CRestlessness), H(CPoorSleep), H(CStrikeNinja)));
        // T6 Heaven十字 → 一字切 → 岚刀｜摆手里：心神不宁、睡眠不佳、防御
        turns.Add(Turn("T6 十字+一字切", P(CHeavenCross), P(CYiCut), Pr(CLanBlade), H(CRestlessness), H(CPoorSleep), H(CDefendNinja)));
        // T7 打击 → 打击｜摆手里：打击、心神不宁、睡眠不佳
        turns.Add(Turn("T7 打击+打击", P(CStrikeNinja), P(CStrikeNinja), H(CStrikeNinja), H(CRestlessness), H(CPoorSleep)));
        // T8 磨刀我杀他去 → 打击 → 岚刀｜摆手里：心神不宁、睡眠不佳、防御
        turns.Add(Turn("T8 刀起", P(CSharpenToKill), P(CStrikeNinja), Pr(CLanBlade), H(CRestlessness), H(CPoorSleep), H(CDefendNinja)));
        // T9 贪婪之手｜摆手里：心神不宁、睡眠不佳、打击、防御
        turns.Add(Turn("T9 收米", P(CHandOfGreed), H(CRestlessness), H(CPoorSleep), H(CStrikeNinja), H(CDefendNinja)));
        // T10 握握手 → 暗秽爬行（未升级）｜摆手里：心神不宁、睡眠不佳、防御
        turns.Add(Turn("T10 蓄能", P(CShakeShakeHands), P(CDarknessCrawl), H(CRestlessness), H(CPoorSleep), H(CDefendNinja)));
        // T11 一字切 → 岚刀 → 防御 → 贪婪（诅咒，摆手里不出）｜摆手里：心神不宁、睡眠不佳
        turns.Add(Turn("T11 单刀+贪婪（诅咒）", P(CYiCut), Pr(CLanBlade), P(CDefendNinja), H(CGreed), H(CRestlessness), H(CPoorSleep)));
        // T12 = T7
        turns.Add(Turn("T12 打击+打击", P(CStrikeNinja), P(CStrikeNinja), H(CStrikeNinja), H(CRestlessness), H(CPoorSleep)));

        return new BossScript { Turns = turns, LoopFrom = 8, LoopLength = 5 };
    }

    private static BossTurn Turn(string note, params ScriptCard?[] cards)
    {
        var list = new List<ScriptCard>();
        foreach (var c in cards) if (c != null) list.Add(c);
        return new BossTurn { Note = note, Cards = list };
    }

    /// <summary>打出去（未升级）。</summary>
    private static ScriptCard? P(string name)
    {
        var t = NinjaTypes.Any(name);
        if (t == null) { NinjaTypes.NoteMissing("牌 " + name); return null; }
        return new ScriptCard { Card = t, Upgraded = false };
    }

    /// <summary>印出来 / 临时造一张（`From = "print"`：岚刀、我们谁也别还手）。</summary>
    private static ScriptCard? Pr(string name)
    {
        var t = NinjaTypes.Any(name);
        if (t == null) { NinjaTypes.NoteMissing("牌 " + name); return null; }
        return new ScriptCard { Card = t, Upgraded = false, From = "print" };
    }

    /// <summary>摆手里不出（作者的 `Hold&lt;T&gt;`）。</summary>
    private static ScriptCard? H(string name)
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
