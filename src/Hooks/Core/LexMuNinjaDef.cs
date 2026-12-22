using System;
using System.Collections.Generic;
using MegaCrit.Sts2.Core.Models;
using CharacterBosses.Monsters;

namespace CharacterBosses.Core;

/// <summary>
/// 第三只蕾忍 Boss：**姆忍**（`NINJA_MU`，第二幕）—— v0.2.1386 起**本模组自己的实现**
/// （native port 阶段 B-4，见 `docs/plans/ninja-native-port.md`）。
///
/// 她是 5 只里最特别的一只：**没有逐回合剧本**，靠 **48 张牌库 + 优先级表**由通用 AI 贪心出牌。
/// 数值照我们之前的改造（`NinjaBossOverrides.PatchMu` 那一套，现在直接写死在下面）：
/// <list type="bullet">
///   <item><b>牌库 48 张</b>：原作者的 42 张做换牌（破击→超能光束 / 压制→扫腿 / 流星雨→伽马爆破 / 压扁→杀灭 /
///         狂乱撕扯→天穹之力 / 葬送→御血术 / 播种→与我一战！/ 七星→飞跃；去 影分身十字斩·啄击），
///         再补 4 张「打击」+ 4 张「防御」散开插进牌库；「哈姆杀所有」×5 张散在牌库中；</item>
///   <item><b>遗物**：藕盒 / 音叉 / 棱彩宝石 / 宾邦(BingBong) / 剃刀牙 / 多利之镜（+ 涅奥的祝福）；
///         作者的「玻璃眼珠 ×9」不再使用（`MuNinjaRelicPatch` 已被我们压掉）；</item>
///   <item><b>进阶</b>：8 = 奥利哈钢、9 = 水银沙漏；</item>
///   <item>能量 3、手牌 5；血量走**涅奥口径**：68 + 120 + 180 = **368**（作者的 300 / 进阶 9 的 350 / 恐惧 400 不再生效）。</item>
/// </list>
///
/// 机制（「哈姆的哈贝贝」/ 死亡轮盘 / 哈姆杀所有 999 / 蕾克拉·辉星锁 999 / 队友阵亡加成）在
/// <see cref="LexMuNinjaMechanics"/> 与 `Powers/LexMuPowers.cs`。
/// </summary>
public static class LexMuNinjaDef
{
    public const string Key = "NINJA_MU";

    public const int CharacterBaseHp = 68;

    /// <summary>
    /// 牌库内容（**不含** 8 张基础牌，基础牌由 <see cref="BasicCycle"/> 另插）。
    ///
    /// ★★ v0.2.1566（用户 2026-12-23）：
    ///   「移除他卡组里的启动流程、究极防御；往他的卡组中塞入 1 张血墙、2 张流光溢彩、
    ///     2 张群星斗篷、2 张残影、2 张火焰屏障、2 张暗影之盾、2 张冰川、2 张回响斩击、2 张冲刺；
    ///     把它们塞入卡组，让攻击牌和技能牌尽量均匀分布」
    ///   ⇒ 删掉 `BootSequence`（启动流程）与 `UltimateDefend`（究极防御 = 卡面中文名「究极防御」），
    ///     补上 `BloodWall`（血墙，原来就有 1 张 ⇒ 现在 2 张）、`Glitterstream`（流光溢彩）、
    ///     `CloakOfStars`（群星斗篷）、`Blur`（残影）、`FlameBarrier`（火焰屏障）、
    ///     `ShadowShield`（暗影之盾）、`Glacier`（冰川）、`EchoingSlash`（回响斩击）、`Dash`（冲刺）。
    ///   「攻击牌和技能牌尽量均匀分布」由 `LexMuNinjaMechanics.ArrangeDeckAlternating`
    ///   在**建好她的影子玩家牌堆那一刻**按真实 `CardType` 重排（这里写的顺序只是初稿）。
    /// </summary>
    internal static readonly string[] DeckCards =
    {
        "ShakeShakeHands", "UltimateStrike", "YiCut", "HamoodKillAll", "DarknessCrawl", "MonkHand",
        "HamoodKick", "Exterminate",
        "FightMe",
        "CelestialMight",
        "Hyperbeam", "HamoodKillAll", "PlayHearthStone", "SandDefendHand", "MambaMissile",
        "Hyperbeam",
        "FightMe", "BlackZiCannon", "Hemokinesis",
        "Leap",
        "HamoodKillAll",
        "LegSweep",
        "WaterSandStorm", "GammaBlade",
        "Hemokinesis",
        "CelestialMight", "Exterminate", "ToricToughness", "HamoodKillAll",
        "AstralPulse", "Shockwave", "GammaBlast", "BloodWall",
        "GammaBlast",
        "Leap", "GetPeopleTax", "HamoodKillAll", "LegSweep",
        // ★ v0.2.1566 新加的 17 张（血墙 1 + 八种各 2）
        "BloodWall",
        "Glitterstream", "CloakOfStars", "Blur", "FlameBarrier", "ShadowShield", "Glacier",
        "EchoingSlash", "Dash",
        "Glitterstream", "CloakOfStars", "Blur", "FlameBarrier", "ShadowShield", "Glacier",
        "EchoingSlash", "Dash",
    };

    /// <summary>基础牌（4 打击 + 4 防御交替，散开插进牌库 —— 见 <see cref="BuildDeck"/>）。</summary>
    private static readonly string[] BasicCycle = { "StrikeNinja", "DefendNinja", "StrikeNinja", "DefendNinja", "StrikeNinja", "DefendNinja", "StrikeNinja", "DefendNinja" };

    internal static readonly string[] RelicNames =
    {
        "LotusBox", "TuningFork", "PrismaticGem", "BingBong", "RazorTooth", "DollysMirror",
    };

    /// <summary>作者的优先序六个分组（0 蕾克拉 → 1 → 2 → 0 费原版 → 1 费原版 → 2 费原版）。</summary>
    internal static readonly string[][] PriorityGroups =
    {
        new[] { "ShakeShakeHands", "DarknessCrawl", "HamoodKick", "ShadeCrossSlash", "MambaMissile", "PlayHearthStone", "BlackZiCannon", "GammaBlade", "YiCut" },
        new[] { "MonkHand", "SandDefendHand", "WaterSandStorm" },
        new[] { "GetPeopleTax" },
        new[] { "Suppress", "MeteorShower", "BootSequence", "AstralPulse", "GammaBlast" },
        new[] { "UltimateStrike", "UltimateDefend", "Squash", "RipAndTear", "Peck", "Break", "Leap", "Hemokinesis", "Devastate", "LegSweep" },
        new[] { "Shockwave", "Exterminate", "ToricToughness", "CelestialMight", "FightMe", "SevenStars", "BloodWall", "Hyperbeam", "Sow" },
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
            Logger.Log($"[CharBoss] 姆忍：角色类型已换成 {t.FullName}");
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

        // 卡组：内容 + 8 张基础牌散开插进来
        var deck = new List<Type>();
        foreach (var name in DeckCards)
        {
            var t = NinjaTypes.Any(name);
            if (t == null) { NinjaTypes.NoteMissing("牌 " + name); continue; }
            deck.Add(t);
        }
        var strike = NinjaTypes.Any("StrikeNinja");
        var defend = NinjaTypes.Any("DefendNinja");
        if (strike != null && defend != null)
        {
            for (int b = 0; b < BasicCycle.Length; b++)
            {
                var t = BasicCycle[b] == "StrikeNinja" ? strike : defend;
                int pos = Math.Min(6 + b * 5, deck.Count);
                deck.Insert(pos, t);
            }
        }
        else { NinjaTypes.NoteMissing("牌 StrikeNinja / DefendNinja（基础牌）"); }
        def.Deck.AddRange(deck);

        foreach (var name in RelicNames)
        {
            var t = NinjaTypes.Any(name);
            if (t == null) { NinjaTypes.NoteMissing("遗物 " + name); continue; }
            def.Relics.Add(t);
        }

        // 优先序：作者六个分组里「这一版牌库里还有的」那些，再补 打击 / 防御
        var live = new HashSet<string>(StringComparer.Ordinal);
        foreach (var t in deck) live.Add(t.Name);
        var priority = new List<Type>();
        foreach (var group in PriorityGroups)
        {
            foreach (var name in group)
            {
                var t = NinjaTypes.Any(name);
                if (t == null) continue;
                if (!live.Contains(t.Name)) continue;        // 换牌换掉的那些就不在优先序里了
                if (!priority.Contains(t)) priority.Add(t);
            }
        }
        if (strike != null && !priority.Contains(strike)) priority.Add(strike);
        if (defend != null && !priority.Contains(defend)) priority.Add(defend);
        def.Priority.AddRange(priority);

        // 进阶遗物：8 = 奥利哈钢、9 = 水银沙漏
        var ori = NinjaTypes.Any("Orichalcum");
        if (ori != null) def.AscensionRelics.Add((8, ori));
        var hourglass = NinjaTypes.Any("MercuryHourglass");
        if (hourglass != null) def.AscensionRelics.Add((9, hourglass));

        // 没有逐回合剧本 ⇒ 四个幕位都不填 ScriptByAct；只挂特殊效果文案与能力
        for (int act = 0; act < def.SpecialLocByAct.Length; act++)
        {
            def.SpecialLocByAct[act] = "NINJA_MU_BOSS.special";
            def.SpecialPowerByAct[act] = typeof(Powers.HamoodBellyPower);
        }
        return def;
    }
}
