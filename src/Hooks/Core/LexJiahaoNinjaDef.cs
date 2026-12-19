using System;
using System.Collections.Generic;
using MegaCrit.Sts2.Core.Models;
using CharacterBosses.Monsters;

namespace CharacterBosses.Core;

/// <summary>
/// 第四只蕾忍 Boss：**嘉豪**（`NINJA_JIAHAO`，第三幕）—— v0.2.1384 起**本模组自己的实现**
/// （native port 阶段 B-2，见 `docs/plans/ninja-native-port.md`）。
///
/// 数值 / 剧本 / 遗物 / 优先序 = 作者（雨烟）`CharBossesNinja` v0.10.22 的原版 ＋ 我们之前的改造：
/// <list type="bullet">
///   <item>**T1 重写**（用户 2026-12-17）：放血 → 双持+ → 艾伦·沃克+ → 握握手（升级）→ 重振精神 →
///         艾伦·沃克+ ×2（双持复制的两张，直接写进剧本、摆手里不出，不再由双持自己印）；</item>
///   <item>**遗物顺序**：准备背包挪到钗后面 ⇒ 藕盒 / 灯笼 / 棱彩宝石 / 骇人头盔 / 钗 / 准备背包（+ 涅奥的祝福）；</item>
///   <item>能量 4、手牌 5；血量走**涅奥口径**：68 + 120 + 180×2 = **548**（作者的 300 / 进阶 9 的 333 不再生效）。</item>
/// </list>
///
/// 「I SEE YOU」（每当她生成牌 ⇒ 同一张复制品塞进所有玩家抽牌堆顶）与「佛和神呐固定给食物」
/// 在 <see cref="LexJiahaoMechanics"/>；恐惧模式的支配（玩家回合结束获得 2 层脆弱）暂时借用附属注册的那一只。
/// </summary>
public static class LexJiahaoNinjaDef
{
    public const string Key = "NINJA_JIAHAO";

    public const int CharacterBaseHp = 68;

    // ── 剧本 / 卡组 / 遗物 / 优先序（短名，运行期解析）────────────────────
    internal const string CStrikeNinja = "StrikeNinja";
    internal const string CDefendNinja = "DefendNinja";
    internal const string CDualWield = "DualWield";
    internal const string CAlanWalker = "AlanWalker";
    internal const string CShakeShakeHands = "ShakeShakeHands";
    internal const string CBloodletting = "Bloodletting";
    internal const string CSecondWind = "SecondWind";
    internal const string CGodAndBuddha = "GodAndBuddha";
    internal const string CLeLiSu = "LeLiSu";
    internal const string CSaltStealth = "SaltStealth";
    internal const string CMengguBanana = "MengguBanana";
    internal const string CDarknessCrawl = "DarknessCrawl";
    internal const string CMambaMissile = "MambaMissile";
    internal const string CPlayHearthStone = "PlayHearthStone";
    internal const string CPlasmaHand = "PlasmaHand";
    internal const string CBladeDefence = "BladeDefence";
    internal const string COiShengLong = "OiShengLong";
    internal const string CBlackZiCannon = "BlackZiCannon";
    internal const string CDarknessShoryuKen = "DarknessShoryuKen";
    internal const string CDragonPunch = "DragonPunch";
    internal const string CPowerJesus = "PowerJesus";

    internal static readonly string[] DeckCards =
    {
        CStrikeNinja, CStrikeNinja, CDefendNinja, CDefendNinja, CDualWield, CAlanWalker,
        CShakeShakeHands, CBloodletting, CSecondWind, CGodAndBuddha, CLeLiSu, CSaltStealth,
        CMengguBanana, CDarknessCrawl, CMambaMissile, CPlayHearthStone, CPlasmaHand,
        CBladeDefence, COiShengLong, CBlackZiCannon, CDarknessShoryuKen, CDragonPunch, CPowerJesus,
    };

    /// <summary>遗物（改造后：准备背包挪到钗后面）。</summary>
    internal static readonly string[] RelicNames =
    {
        "LotusBox", "Lantern", "PrismaticGem", "IntimidatingHelmet", "Sai", "BagOfPreparation",
    };

    internal static readonly string[] PriorityCards =
    {
        CDualWield, CShakeShakeHands, CBloodletting, CAlanWalker, CSecondWind, CGodAndBuddha,
        CSaltStealth, CLeLiSu, CMengguBanana, CDarknessCrawl, CMambaMissile, CPlayHearthStone,
        CPlasmaHand, CBladeDefence, COiShengLong, CBlackZiCannon, CDarknessShoryuKen, CDragonPunch,
        CStrikeNinja, CDefendNinja,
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
            Logger.Log($"[CharBoss] 嘉豪：角色类型已换成 {t.FullName}");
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
            Energy = new[] { 4, 4, 4, 4 },      // 嘉豪 4 费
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
            def.SpecialLocByAct[act] = "NINJA_JIAHAO_BOSS.special";
            def.SpecialPowerByAct[act] = typeof(Powers.SeeYouPower);
            def.ScriptByAct[act] = script;
        }
        return def;
    }

    // ── 剧本：11 回合、循环 7~11（原版顺序，T1 用用户的改写）──────────────
    private static BossScript BuildScript()
    {
        var turns = new List<BossTurn>();

        // T1（用户 2026-12-17 重写）：放血 → 双持+ → 艾伦·沃克+ → 握握手+ → 重振精神 → 艾伦·沃克+ ×2（摆手里不出）
        turns.Add(Turn("T1 双持+艾伦沃克（印牌已写进剧本）",
            P(CBloodletting), P(CDualWield, true), P(CAlanWalker, true), P(CShakeShakeHands, true), P(CSecondWind),
            PrintHeld(CAlanWalker, true), PrintHeld(CAlanWalker, true)));

        turns.Add(Turn("T2 佛和神呐+拿盐",
            P(CGodAndBuddha, true), P(CLeLiSu), P(CSaltStealth), P(CGodAndBuddha, true), P(CMengguBanana), P(CDarknessCrawl)));

        turns.Add(Turn("T3 导弹+炉石+握握手+佛和神呐+香蕉",
            P(CMambaMissile), P(CPlayHearthStone), P(CShakeShakeHands, true), P(CGodAndBuddha, true), P(CMengguBanana)));

        turns.Add(Turn("T4 防卫+离子手+升龙+大炮",
            P(CBladeDefence), P(CPlasmaHand), P(COiShengLong), P(CBlackZiCannon)));

        // ★★ v0.2.1486（用户 2026-12-19：「**第五回合的黑暗紊乱升龙应该固定烧神大力耶稣**」）：
        //   神大力耶稣这一格同时标 `HoldInstead`（照旧留在手里、这回合不打）+ `Burned`（点名「被烧掉」）。
        //   黑暗紊乱升龙忍术成立时会「随机烧手牌一张」（`Rng.CombatCardSelection.NextItem`），
        //   由 `Patches/NinjaHandRandomBurnPickPatch` 认 `Burned` 这张 ⇒ 固定烧神大力耶稣。
        turns.Add(Turn("T5 黑暗紊乱升龙+龙火拳+佛和神呐+香蕉（升龙烧神大力耶稣）",
            P(CDarknessShoryuKen), P(CDragonPunch), P(CGodAndBuddha, true), P(CMengguBanana),
            HoldBurn(CPowerJesus)));

        turns.Add(Turn("T6 握握手+佛和神呐+香蕉+攻防",
            P(CShakeShakeHands, true), P(CGodAndBuddha, true), P(CMengguBanana), P(CStrikeNinja), P(CDefendNinja)));

        turns.Add(Turn("T7 佛和神呐+勒里酥+拿盐",
            P(CGodAndBuddha, true), P(CLeLiSu), P(CSaltStealth), P(CDefendNinja)));

        turns.Add(Turn("T8 导弹+离子手+握握手",
            P(CMambaMissile), P(CPlasmaHand), P(CShakeShakeHands, true), Hold(CPlayHearthStone)));

        turns.Add(Turn("T9 防卫+升龙+佛和神呐+攻防",
            P(CBladeDefence), P(COiShengLong), P(CGodAndBuddha, true), P(CLeLiSu), P(CStrikeNinja), P(CDefendNinja)));

        turns.Add(Turn("T10 紊乱升龙+龙火拳+佛和神呐+香蕉",
            P(CDarknessShoryuKen), P(CDragonPunch), P(CGodAndBuddha, true), P(CMengguBanana), Hold(CPowerJesus)));

        turns.Add(Turn("T11 守+握握手+佛和神呐+勒里酥",
            P(CShakeShakeHands, true), P(CGodAndBuddha, true), P(CLeLiSu), P(CStrikeNinja), P(CDefendNinja), P(CDefendNinja)));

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

    /// <summary>印出来的牌 + 摆手里不出（T1 那两张被重振精神消耗的复制品）。</summary>
    private static ScriptCard? PrintHeld(string name, bool upgraded)
    {
        var t = NinjaTypes.Any(name);
        if (t == null) { NinjaTypes.NoteMissing("牌 " + name); return null; }
        return new ScriptCard { Card = t, Upgraded = upgraded, From = "print", HoldInstead = true };
    }

    /// <summary>摆手里不出（作者的 `Hold&lt;T&gt;`：`HoldInstead`）。</summary>
    private static ScriptCard? Hold(string name)
    {
        var t = NinjaTypes.Any(name);
        if (t == null) { NinjaTypes.NoteMissing("牌 " + name); return null; }
        return new ScriptCard { Card = t, HoldInstead = true };
    }

    /// <summary>
    /// ★ v0.2.1486：**留在手里不出、但点名「被别的牌烧掉」**（`HoldInstead` + `Burned`）。
    /// 用户 2026-12-19：「第五回合的黑暗紊乱升龙应该固定烧神大力耶稣」。
    /// </summary>
    private static ScriptCard? HoldBurn(string name)
    {
        var t = NinjaTypes.Any(name);
        if (t == null) { NinjaTypes.NoteMissing("牌 " + name); return null; }
        return new ScriptCard { Card = t, HoldInstead = true, Burned = true };
    }
}
