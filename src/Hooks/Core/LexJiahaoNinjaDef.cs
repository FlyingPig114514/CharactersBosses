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
///   <item>**v0.2.1497 剧本大改**（用户 2026-12-20，逐条见各回合的注释）：
///         原第 6 回合（握握手→**防御**）挪到**第 2 回合**，原 2~5 回合顺延成 3~6 回合；
///         拿盐固定塞暗秽爬行（T3/T7）；原 T2 末尾加升龙（空手不烧牌）；原 T3 去掉握握手；
///         原 T4/T5 末尾各加一张防御；T7 勒里酥→内蒙古区大香蕉、防御→暗秽爬行；T8 末尾加防御；
///         T10 改成 放血/龙火拳/双持+(塞 2 张升龙)/升龙×2(各烧一张升龙)/防御；
///         T11 改成 佛和神呐(塞勒里酥)/勒里酥/打击/防御/佛和神呐(塞好荔枝)/好荔枝/重振精神(空手)。</item>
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
    internal const string CLizhi = "Lizhi";                        // 好荔枝（第 11 回合第二张佛和神呐给的那张）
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

        // ★★ v0.2.1501（用户 2026-12-20）：
        //   · **进阶 8**：额外获得「腰带扣」（`BeltBuckle`）+「红面具」（`RedMask`）；
        //   · **进阶 9**：额外获得「玉之剑」（`SwordOfJade`）—— 状态条上的顺序要**插在
        //     「涅奥的祝福」与「灯笼」之间**。显示顺序由 `BossStatusRow.OrderRelics` 把
        //     涅奥的祝福挪到第 2 格，所以这里用 `AscensionRelicsByAct` 的 `InsertBefore=灯笼`
        //     （它插在遗物队列里灯笼之前）⇒ 最终显示为 藕盒 / 涅奥的祝福 / **玉之剑** / 灯笼 / …
        def.AscensionRelics.Add((8, typeof(MegaCrit.Sts2.Core.Models.Relics.BeltBuckle)));
        def.AscensionRelics.Add((8, typeof(MegaCrit.Sts2.Core.Models.Relics.RedMask)));
        def.AscensionRelicsByAct.Add((9, 0,
            typeof(MegaCrit.Sts2.Core.Models.Relics.SwordOfJade),
            typeof(MegaCrit.Sts2.Core.Models.Relics.Lantern)));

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

        // ★★ v0.2.1497（用户 2026-12-20）：原「第 6 回合」挪到**第 2 回合**，并把那张握握手换成防御；
        //   原来的 2~5 回合往后顺延成 3~6 回合。
        turns.Add(Turn("T2 佛和神呐+香蕉+攻防（两张防御）",
            P(CGodAndBuddha, true), P(CMengguBanana), P(CStrikeNinja), P(CDefendNinja), P(CDefendNinja)));

        // ★★ v0.2.1497（用户 2026-12-20）：
        //   · 末尾加一张「黑暗紊乱升龙」—— 此刻手牌已经空了 ⇒ 它一张牌都烧不到；
        //   · 「拿盐弄模糊不清」变化出来的那张**固定是暗秽爬行**
        //     （见 `Patches/NinjaSaltTransformFixPatch`，原来是随机牌）。
        turns.Add(Turn("T3 佛和神呐+勒里酥+拿盐(塞暗秽爬行)+佛和神呐+香蕉+暗秽爬行+黑暗紊乱升龙(空手不烧牌)",
            P(CGodAndBuddha, true), P(CLeLiSu), P(CSaltStealth), P(CGodAndBuddha, true), P(CMengguBanana),
            P(CDarknessCrawl), P(CDarknessShoryuKen)));

        // v0.2.1497：移除「握握手，握握双手」
        turns.Add(Turn("T4 导弹+炉石+佛和神呐+香蕉",
            P(CMambaMissile), P(CPlayHearthStone), P(CGodAndBuddha, true), P(CMengguBanana)));

        // v0.2.1497：末尾加一张「防御」
        turns.Add(Turn("T5 防卫+离子手+升龙+大炮+防御",
            // ★★ v0.2.1499（用户 2026-12-20）：「**全难度升级离子手**」⇒ 两张离子手都写成升级版。
            P(CBladeDefence), P(CPlasmaHand, true), P(COiShengLong), P(CBlackZiCannon), P(CDefendNinja)));

        // ★★ v0.2.1486（用户 2026-12-19：「**黑暗紊乱升龙应该固定烧神大力耶稣**」）：
        //   神大力耶稣这一格同时标 `HoldInstead`（照旧留在手里、这回合不打）+ `Burned`（点名「被烧掉」）。
        //   黑暗紊乱升龙忍术成立时会「随机烧手牌一张」（`Rng.CombatCardSelection.NextItem`），
        //   由 `Patches/NinjaHandRandomBurnPickPatch` 认 `Burned` 这张 ⇒ 固定烧神大力耶稣。
        // v0.2.1497：末尾再加一张「防御」。
        turns.Add(Turn("T6 黑暗紊乱升龙+龙火拳+佛和神呐+香蕉（升龙烧神大力耶稣）+防御",
            P(CDarknessShoryuKen), P(CDragonPunch), P(CGodAndBuddha, true), P(CMengguBanana),
            HoldBurn(CPowerJesus), P(CDefendNinja)));

        // v0.2.1497（用户）：第 x 回合 —— 勒里酥换成内蒙古区大香蕉、防御换成暗秽爬行。
        turns.Add(Turn("T7 佛和神呐+香蕉+拿盐(塞暗秽爬行)+暗秽爬行",
            P(CGodAndBuddha, true), P(CMengguBanana), P(CSaltStealth), P(CDarknessCrawl)));

        // v0.2.1497：末尾加一张「防御」（炉石照旧摆手里不出）。
        turns.Add(Turn("T8 导弹+离子手+握握手+防御",
            P(CMambaMissile), P(CPlasmaHand, true), P(CShakeShakeHands, true), Hold(CPlayHearthStone), P(CDefendNinja)));

        turns.Add(Turn("T9 防卫+升龙+佛和神呐+攻防",
            P(CBladeDefence), P(COiShengLong), P(CGodAndBuddha, true), P(CLeLiSu), P(CStrikeNinja), P(CDefendNinja)));

        // ★★ v0.2.1497（用户）：「x+3 回合改为 放血、龙火拳、双持（给玩家塞两张黑暗紊乱升龙）、
        //   黑暗紊乱升龙（烧一张黑暗紊乱升龙）、黑暗紊乱升龙（烧一张黑暗紊乱升龙）、防御」。
        //
        // 三件事要对上：
        //   · **双持+**（`DualWield` 升级版：2 张复制品；不升级只有 1 张 ⇒ 必须写 `true`）
        //     会去复制手牌里的一张攻击/能力牌 —— 它印牌那一步被 `NinjaBossNoGeneratedCardsPatch` 拦住，
        //     但 `LexJiahaoMechanics.OnPrinted` 的 I SEE YOU 照样把「要印的那张」复制给所有玩家
        //     ⇒ **玩家拿到 2 张黑暗紊乱升龙**；
        //     这里用 `PickOrder` 把自动选择器钉死在「黑暗紊乱升龙」（不然它会挑 2 费的龙火拳）；
        //   · 两张被烧的「黑暗紊乱升龙」：两张 `Burned` 点名（`HoldBurn`）——
        //     由 `NinjaExhaustBurnSwapPatch` 把「随机烧手牌」换成点名的那张（固定烧升龙）；
        //   · 放血(0 费) → 龙火拳(2) → 双持(1) → 升龙(0) → 升龙(0) → 防御(1) = 4 费，正好 4 点能量。
        //   ⚠ 手牌里因此有 **4 张**「黑暗紊乱升龙」：两张被烧（`HoldBurn`）、两张打出去（`P`）。
        //     被烧的那两张写在前面，规划期先被它们占掉；执行期的烧牌点名也优先挑
        //     「不在本回合计划里」的那张（见 `NinjaExhaustBurnSwapPatch.BurnedCardInHand`）。
        turns.Add(TurnWithPick("T10 放血+龙火拳+双持+(塞2张升龙)+升龙(烧升龙)+升龙(烧升龙)+防御",
            new[] { CDarknessShoryuKen },
            P(CBloodletting), P(CDragonPunch), P(CDualWield, true),
            HoldBurn(CDarknessShoryuKen), HoldBurn(CDarknessShoryuKen),
            P(CDarknessShoryuKen), P(CDarknessShoryuKen),
            P(CDefendNinja)));

        // ★★ v0.2.1499（用户 2026-12-20）：「x+4 回合改为 佛和神啊+（给玩家塞内蒙古区的大香蕉）、
        //   内蒙古区的大香蕉、佛和神啊+（给玩家塞好荔枝）、好荔枝、重振精神（什么都不烧）」。
        //   （上一版这里是 勒里酥/勒里酥/打击/防御/…，用户把第一张食物换成大香蕉并删掉打击与防御。）
        //   · 两张「佛和神呐+」给玩家的食物由 `LexJiahaoMechanics.FoodForTurn` 点名：
        //     本回合第 1 张 → 内蒙古区的大香蕉、第 2 张 → 好荔枝（`Lizhi`）；
        //   · 两种食物本来就在手牌里，所以佛和神呐走「沿用手里已有的那张」那一支，
        //     再经 I SEE YOU 复制给所有玩家；
        //   · 末尾的「重振精神」出手时手牌已经空了 ⇒ 一张都烧不到（用户原话「什么都不烧」）。
        turns.Add(Turn("T11 佛和神呐(塞大香蕉)+大香蕉+佛和神呐(塞好荔枝)+好荔枝+重振精神(空手)",
            P(CGodAndBuddha, true), P(CMengguBanana),
            P(CGodAndBuddha, true), P(CLizhi), P(CSecondWind)));

        return new BossScript { Turns = turns, LoopFrom = 7, LoopLength = 5 };
    }

    /// <summary>带「自动选择器点名」的一回合（见 <see cref="BossTurn.PickOrder"/>）。</summary>
    private static BossTurn TurnWithPick(string note, string[] pickEntries, params ScriptCard?[] cards)
    {
        var turn = Turn(note, cards);
        foreach (var name in pickEntries)
        {
            var t = NinjaTypes.Any(name);
            if (t == null) { NinjaTypes.NoteMissing("点名 " + name); continue; }
            turn.PickOrder.Add(t);
        }
        return turn;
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
