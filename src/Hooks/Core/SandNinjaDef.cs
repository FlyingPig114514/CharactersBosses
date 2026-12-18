using System;
using System.Collections.Generic;
using MegaCrit.Sts2.Core.Models;
using CharacterBosses.Monsters;

namespace CharacterBosses.Core;

/// <summary>
/// 第六只蕾忍 Boss：**砂忍**（`NINJA_SAND`，第三幕 3 号）—— v0.2.1406 起**本模组自己的实现**
/// （native port 阶段 F；作者：虚空大队友 `CharBossesSand` v0.1.13，源码在
/// `mods\砂忍CharBossesSand_v0.1.13\src\`，只读对照）。
///
/// 作者原设定（逐条保留）：
/// <list type="bullet">
///   <item>血量：作者写 300（进阶 9 起 325，恐惧模式 350，已含遗物加的血上限）——
///         ⚠ **本模组统一走涅奥口径**（用户 2026-12-17：「将所有蕾忍 boss 的生命值都改成符合涅奥的祝福的」）
///         ⇒ 实际 68 + 120 + 180×2 = **548**（见 <see cref="NinjaBossRules.HpFor"/>）；</item>
///   <item>遗物：香飘飘热饮 / 灯笼 / 欧洛巴斯之触 / 护喉甲 / 皮草大衣 / 锚（+ 框架自动挂的涅奥的祝福），
///         顺序见 <see cref="OrderedRelicNames"/>（涅奥的第二位）；</item>
///   <item>专属机制「**sabi**」（<c>Powers.SandSabiPower</c>）：玩家的**攻击牌**没打穿 ⇒ 玩家随机吃 1 种负面；
///         打穿了（蕾忍掉血）⇒ 蕾忍失去 1 层**沙壁**；</item>
///   <item>**沙壁**（`LexNinja2` 的 `SandWall`）：她自己回合开始按层数获得格挡并衰减，
///         有「寒砂碧泪凝」只掉 1 层，否则减半 —— 这一段由蕾忍模组自己结算，我们**不重复补**
///         （作者 v0.1.13 的注释：早期他自己补过一份 ⇒ 每回合两次格挡、也衰减两次，已删）；</item>
///   <item>整场写死牌序：T1 起沙，之后 **T2~T8 七回合循环**（叠沙壁 → 砂暴 → 罗汉手 → 佛和神呐 → 龟沙 → 无影脚）；</item>
///   <item>循环里塞三张腐朽 + 一张疑虑 + 一张羞耻：都是真牌且**不可打出**，既占出牌位，
///         又在回合末让蕾忍自己吃 2 点伤害 / 虚弱 / 脆弱；</item>
///   <item>每回合 2 费（3 − 涅奥的祝福 1）、最多 3 张牌；第 1 回合灯笼 +1 ⇒ 3 费（框架自己会补这笔）。</item>
/// </list>
///
/// ⚠ Key / 遭遇 id 按本模组口径（v0.2.1403/1405 定的规矩：`NINJA_<名字>`）：
///   `NINJA_SAND` → 怪物 `MONSTER.NINJA_SAND_BOSS`、遭遇 `ENCOUNTER.NINJA_SAND_BOSS_ENCOUNTER`
///   （控制台 `fight NINJA_SAND_BOSS_ENCOUNTER`）。作者附属那套叫 `SAND_NINJA_ENCOUNTER` / Key `LEXNINJA_SAND`。
/// </summary>
public static class SandNinjaDef
{
    public const string Key = "NINJA_SAND";

    /// <summary>作者那一版的版本号（日志里报出来，方便对照）。</summary>
    public const string AuthorVersion = "0.1.13";

    /// <summary>第三幕（0 基下标 2）。</summary>
    public const int ActIndex = 2;

    /// <summary>候选池里的序号：第三幕第 3 位，接厨忍（1 号）、嘉豪忍（2 号）后面。</summary>
    public const int ActNumber = 3;

    /// <summary>蕾忍角色（`LexNinja2`）的基础血量 —— 涅奥口径的起算值。</summary>
    public const int CharacterBaseHp = 68;

    /// <summary>作者口径的血量（已含遗物加的血上限）。本模组**不用**它算实际血量，只留作对照 / 文档。</summary>
    public const int AuthorBaseHp = 300;
    public const int AuthorAscendedHp = 325;
    public const int AuthorDreadHp = 350;
    public const int HighAscension = 9;

    /// <summary>表面上 3 费（涅奥的祝福 −1 ⇒ 场上 2 费；第 1 回合灯笼 +1 ⇒ 3 费）。</summary>
    public const int BaseEnergy = 3;

    /// <summary>香飘飘热饮（藕盒的升级版）：每个自己回合开始 +2 蕾克拉。</summary>
    public const int KelaPerTurn = 2;

    // ── 剧本 / 卡组 / 遗物 / 优先序（短名，运行期解析）────────────────────
    internal const string CShakeShakeHands = "ShakeShakeHands";   // 握握手，握握双手
    internal const string CStrikeNinja = "StrikeNinja";           // 打击
    internal const string CDefendNinja = "DefendNinja";           // 防御
    internal const string CStoneStrong = "StoneStrong";           // 牢石耐击术
    internal const string CBuildSandWall = "BuildSandWall";       // 寒砂碧泪凝
    internal const string CWaterSandStorm = "WaterSandStorm";     // 水之砂暴
    internal const string CSandDefendHand = "SandDefendHand";     // 沙防掩意手
    internal const string CMonkHand = "MonkHand";                 // 罗汉手
    internal const string CGodAndBuddha = "GodAndBuddha";         // 佛和神呐
    internal const string CLizhi = "Lizhi";                       // 好荔枝（印出来的 Token）
    internal const string CHamoodKick = "HamoodKick";             // 哈姆爷大无影脚
    internal const string CDecay = "Decay";                       // 腐朽（**原版**诅咒）
    internal const string CDoubt = "Doubt";                       // 疑虑（**原版**诅咒）
    internal const string CShame = "Shame";                       // 羞耻（**原版**诅咒）

    /// <summary>剧本 / 卡组用到的牌短名（顺序 = 作者 `BuildDefinition` 里 Deck 的顺序）。</summary>
    internal static readonly string[] DeckCards =
    {
        CShakeShakeHands, CStrikeNinja, CDefendNinja, CStoneStrong, CBuildSandWall,
        CWaterSandStorm, CGodAndBuddha, CLizhi, CHamoodKick, CMonkHand, CSandDefendHand,
        CDecay, CDoubt, CShame,
    };

    /// <summary>遗物短名（作者的顺序；涅奥的祝福由框架挂，之后由 `SandNinjaMechanics.ReorderRelics` 插到第二位）。</summary>
    internal static readonly string[] RelicNames =
    {
        "XiangPiaoPiao",   // 香飘飘热饮（蕾忍的藕盒升级版：每回合 +2 蕾克拉）
        "Lantern",         // 灯笼（第 1 回合 +1 能量）
        "TouchOfOrobas",   // 欧洛巴斯之触（只做展示，见 mechanics 里的守卫）
        "Gorget",          // 护喉甲
        "FurCoat",         // 皮草大衣（只做展示，见 mechanics 里的守卫）
        "Anchor",          // 锚（战斗开始 10 格挡）
    };

    /// <summary>遗物在能力条上的**期望顺序**（含「涅奥的祝福」那一格；"Neow" = 按类型名含 Neow 匹配）。</summary>
    internal static readonly string[] OrderedRelicNames =
    {
        "XiangPiaoPiao", "Neow", "Lantern", "TouchOfOrobas", "Gorget", "FurCoat", "Anchor",
    };

    /// <summary>出牌优先序（作者原表：0 费先，再叠沙壁，再佛和神呐，打人的牌，好荔枝压轴）。</summary>
    internal static readonly string[] PriorityCards =
    {
        CShakeShakeHands, CHamoodKick, CStoneStrong, CBuildSandWall, CSandDefendHand,
        CGodAndBuddha, CWaterSandStorm, CMonkHand, CStrikeNinja, CDefendNinja, CLizhi,
    };

    /// <summary>
    /// 回合开始会被补升级的牌（作者 `UpgradeHandNinjaHand` 那张表的**砂忍版**）：
    /// 作者附属没写这张表（他的每张牌都按剧本原样打）⇒ 留空，别再凭空升级。
    /// </summary>
    internal static readonly string[] HandUpgradeEntries = Array.Empty<string>();

    private static readonly Lazy<BossDefinition> _def = new(Build, isThreadSafe: true);

    public static BossDefinition Def => _def.Value;

    /// <summary>把「蕾忍角色」的真实 `CharacterModel` 类型写回定义（没装蕾忍模组就保持占位符）。</summary>
    internal static void EnsureCharacterType()
    {
        try
        {
            if (Def.CharacterType != null && Def.CharacterType != BossDefs.PlaceholderCharacterType) return;
            var t = NinjaTypes.T("LexNinja2");
            if (t == null) return;
            Def.CharacterType = t;
            Logger.Log($"[CharBoss] 砂忍：角色类型已换成 {t.FullName}");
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
            // 血量真正由 NinjaSandBoss.MinInitialHp/MaxInitialHp（= NinjaBossRules.HpFor）给，这里只是占位
            Hp = new[] { CharacterBaseHp, CharacterBaseHp, CharacterBaseHp, CharacterBaseHp },
            // 涅奥的祝福 −1 能量上限 ⇒ 实战 2 费（第 1 回合灯笼 +1 ⇒ 3）
            Energy = new[] { BaseEnergy, BaseEnergy, BaseEnergy, BaseEnergy },
            // 5 − 涅奥的祝福少抽 2 ⇒ 场上 3 张；剧本印的「好荔枝」不占这 3 张
            HandSize = new[] { 5, 5, 5, 5 },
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
        foreach (var name in PriorityCards)
        {
            var t = NinjaTypes.Any(name);
            if (t != null) def.Priority.Add(t);
        }

        // 剧本与特殊效果：四幕都挂同一份（控制台 fight 是在「当前这一局所在的幕」开房 ⇒
        // 只写第三幕会取不到剧本）
        var script = BuildScript();
        for (int act = 0; act < def.ScriptByAct.Length; act++)
        {
            def.SpecialLocByAct[act] = "NINJA_SAND_BOSS.special";
            def.SpecialPowerByAct[act] = typeof(Powers.SandSabiPower);
            def.ScriptByAct[act] = script;
        }
        return def;
    }

    // ── 剧本（逐字照作者的 BuildScript：T1 起沙，T2~T8 七回合循环）──────────
    private static BossScript BuildScript()
    {
        var turns = new List<BossTurn>();

        // T1：握握手+（0 费）→ 牢石耐击术（1 费）→ 寒砂碧泪凝（2 费），正好吃掉灯笼给的 3 费
        turns.Add(Turn("T1 起沙",
            P(CShakeShakeHands, true), P(CStoneStrong), P(CBuildSandWall)));

        // T2：沙防掩意手（1 费：格挡 + 忍术 +6 沙壁）→ 打击（1 费）；腐朽（回合末自己吃 2 点伤害）
        turns.Add(Turn("T2 叠沙壁",
            P(CSandDefendHand), P(CStrikeNinja), P(CDecay)));

        // T3：水之砂暴（1 费，按沙壁层数打全体）→ 防御；疑虑（回合末自己 1 虚弱）
        turns.Add(Turn("T3 砂暴",
            P(CWaterSandStorm), P(CDefendNinja), P(CDoubt)));

        // T4：罗汉手（1 费，按格挡打）→ 防御；羞耻（回合末自己 1 脆弱）
        turns.Add(Turn("T4 罗汉手",
            P(CMonkHand), P(CDefendNinja), P(CShame)));

        // T5：打击 → 防御；腐朽
        turns.Add(Turn("T5 打击+防御",
            P(CStrikeNinja), P(CDefendNinja), P(CDecay)));

        // T6：佛和神呐（升级 + 本回合 0 费）→ 打击 → 防御，剧本印一张 好荔枝（3 虚弱 3 易伤）
        // ⚠ 作者写的是 `CostOverride = 0`（只影响记账）；我们照手忍那套用 `Free()`（`CostThisTurn = 0`
        //   改这张实例的真实耗能）⇒ 卡面 / 意图 / 实扣三者一致。
        turns.Add(Turn("T6 佛和神呐",
            Free(CGodAndBuddha, upgraded: true), P(CStrikeNinja), P(CDefendNinja), Print(CLizhi)));

        // T7：两张防御 + 腐朽
        turns.Add(Turn("T7 龟沙",
            P(CDefendNinja), P(CDefendNinja), P(CDecay)));

        // T8：哈姆爷大无影脚（0 费群体 15）+ 防御 + 握握手
        turns.Add(Turn("T8 无影脚",
            P(CHamoodKick), P(CDefendNinja), P(CShakeShakeHands, true)));

        return new BossScript { Turns = turns, LoopFrom = 2, LoopLength = 7 };
    }

    private static BossTurn Turn(string note, params ScriptCard?[] cards)
    {
        var list = new List<ScriptCard>();
        foreach (var c in cards) if (c != null) list.Add(c);
        return new BossTurn { Note = note, Cards = list };
    }

    /// <summary>要打出的牌（解析不到就返回 null ⇒ 这一格剔掉，不让整场崩）。</summary>
    private static ScriptCard? P(string name, bool upgraded = false)
    {
        var t = NinjaTypes.Any(name);
        if (t == null) { NinjaTypes.NoteMissing("牌 " + name); return null; }
        return new ScriptCard { Card = t, Upgraded = upgraded };
    }

    /// <summary>**0 费**打出（`CostThisTurn = 0` 改的是这一张实例的 `EnergyCost`）。</summary>
    private static ScriptCard? Free(string name, bool upgraded = false)
    {
        var t = NinjaTypes.Any(name);
        if (t == null) { NinjaTypes.NoteMissing("牌 " + name); return null; }
        return new ScriptCard { Card = t, Upgraded = upgraded, CostThisTurn = 0 };
    }

    /// <summary>印出来的牌（`From = "print"`，不占手牌位；砂忍的「好荔枝」走这条路）。</summary>
    private static ScriptCard? Print(string name, bool upgraded = false)
    {
        var t = NinjaTypes.Any(name);
        if (t == null) { NinjaTypes.NoteMissing("牌 " + name); return null; }
        return new ScriptCard { Card = t, Upgraded = upgraded, From = "print" };
    }
}
