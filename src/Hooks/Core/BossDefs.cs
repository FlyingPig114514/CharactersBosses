using System;
using System.Collections.Generic;
using MegaCrit.Sts2.Core.Models.Cards;
using MegaCrit.Sts2.Core.Models.Relics;

namespace CharacterBosses.Core;

// ★ v0.2.1475（用户 2026-12-19：日志里那一大堆「虔信」）：同一条只打一次。
internal static class BossDefLogOnce { internal static bool WatcherAsc9; }

/// <summary>
/// Boss 定义的登记表。★用户设计 Boss 主要编辑这里。
///
/// 5 个原版角色各占一个定义，各有 4 档（第 1/2/3/终 幕）HP、能量、手牌数。
/// 铁甲战士三档已按「易伤流」主题设计好（样板）；
/// 其余 4 个角色的卡组留空 → 由 <see cref="BossLoadout"/> 用该角色起始卡组占位，
/// 等你把自己的设计填进 DeckByAct 即可，不需要改其它文件。
/// </summary>
public static class BossDefs
{
    /// <summary>
    /// 观者 Boss 的**占位角色类型**（运行期由 `RefreshWatcherCharacterType` 换成真的观者角色）。
    /// ★ v0.2.732（用户 2026-11-17，官方主线更新到 0.111 之后）：原来这里写死 `Characters.Fool`（愚者）——
    ///   那是 **0.113 测试分支才有的角色**，0.111 正式版里没有这个类型，0.111 构建编译期就找不到。
    ///   现在按构建分支走：0.113（beta）继续用 `Fool`，0.111（正式）用 `DeprecatedCharacter`（两版都有）。
    ///   三个定义（`FOOL_BOSS` / `WATCHER_DIVINITY` / `WATCHER_OMEGA` 观测变体）与两处「还是不是占位符」的判断
    ///   （`BossFrameTickPatch` / `CharBossMonster.Descriptor`）都走它。
    public static readonly Type PlaceholderCharacterType =
#if STS2_113
        // ★ v0.2.745（严重回归修复）：这里以前写成了 `PlaceholderCharacterType;`（**自己赋值给自己**），
        //   是 v0.2.732 做「111/113 条件编译拆分」时被脚本改坏的 —— 结果 0.113 构建里这个字段
        //   运行时是 **null** ⇒ 所有走它的定义（愚者 `FOOL_BOSS`，以及刷新前的观者三家）都拿到
        //   `CharacterType == null` ⇒ `ShadowPlayerFactory.Attach` 里 `ModelDb.GetId(null)` 直接 NRE
        //   ⇒ 影子玩家没建起来 ⇒ `PrepareTurn` 失败 ⇒ **Boss 全程不动、意图全空、立绘/图标退回占位**
        //   （用户截图：557 血的愚者站着不出手，地图图标是占位图；日志 `PrepareTurn failed` /
        //   `FOOL_BOSS 读角色基础血量失败` 都是这一条）。
        typeof(MegaCrit.Sts2.Core.Models.Characters.Fool);
#else
        typeof(MegaCrit.Sts2.Core.Models.Characters.DeprecatedCharacter);
#endif

    // ─────────── 铁甲战士的三套卡组（按幕） ───────────
    // 第 1 幕：易伤流 —— 交付的样板
    private static readonly List<Type> IroncladAct1 = new()
    {
        typeof(Bash), typeof(Bash),          // 痛击：伤害 + 易伤
        typeof(Tremble),                     // 战栗：纯易伤
        typeof(Thunderclap),                 // 闪电霹雳：AOE 伤害 + 易伤
        typeof(Taunt),                       // 挑衅：格挡 + 易伤
        typeof(Uppercut),                    // 上勾拳：伤害 + 虚弱 + 易伤
        typeof(Break),                       // 破击：伤害 + 易伤
        typeof(Bully),                       // 欺凌：每层易伤额外伤害
        typeof(Cruelty),                     // 残酷：易伤敌人额外受伤（能力）
        typeof(Dominate),                    // 主宰：每层易伤换力量（能力）
        typeof(IronWave),                    // 铁斩波：格挡 + 伤害
        // 注意：巨像(Colossus) 这类「本回合」自保牌对 Boss 是失效的，见下面 SkipCards 的说明
        typeof(StrikeIronclad), typeof(StrikeIronclad),
        typeof(DefendIronclad), typeof(DefendIronclad),
    };

    // 第 3 幕：恶魔形态 + 重锤的力量爆发，配壁垒格挡引擎
    private static readonly List<Type> IroncladAct3 = new()
    {
        typeof(DemonForm),
        typeof(Inflame), typeof(Inflame),
        typeof(Bludgeon), typeof(Bludgeon),
        typeof(TwinStrike),
        typeof(Uppercut),
        typeof(Bash),
        typeof(Impervious), typeof(Impervious),
        typeof(Barricade),                   // 壁垒：格挡不清空
        typeof(Juggernaut),                  // 势不可当：格挡换伤害
        typeof(StrikeIronclad), typeof(StrikeIronclad),
        typeof(DefendIronclad), typeof(DefendIronclad),
    };

    /// <summary>铁甲战士：易伤流 → 易伤+力量 → 力量爆发。</summary>
    public static readonly BossDefinition Ironclad = new()
    {
        Key = "IRONCLAD_BOSS",
        VisualScene = "ironclad",
        CharacterType = typeof(MegaCrit.Sts2.Core.Models.Characters.Ironclad),
        // ★ 2026-12-04（用户）：「让战士说话的条件和他打出攻击牌时『吼叫』的条件相同（叫的同时说话），
        //   每次从这三句里随机挑一句；死亡时不说话（原来的死亡吼叫保留）」。
        //   吼叫的判据在 `Core/BossVoice.AttackVoiceCards`：每回合**第一次**打出
        //   痛击/完美打击/突破/全身撞击/巨石/彼岸咆哮/闪电霹雳/欺凌 之一，且**伤害落地那一刻**才响
        //   （`Patches/IroncladBossAttackVoicePatch` 的 `Hook.AfterDamageGiven` 前缀）。
        //   我们把气泡挂在同一个位置 ⇒ 「叫」和「说」永远同时发生。
        //   第 1 条是两个换行的两句（和官方那种两行台词一样），渲染时分行显示。
        RoarLines = new List<(string Table, string Key)>
        {
            ("monsters", "IRONCLAD_BOSS.line.roar_1"),   // 敌人……\n杀戮……
            ("monsters", "IRONCLAD_BOSS.line.roar_2"),   // 杀戮……
            ("monsters", "IRONCLAD_BOSS.line.roar_3"),   // ……受死
        },
        // 基础血量 = 角色起始血量（统一，不按幕递增；逐幕变强只靠涅奥祝福：拾起 +120、每进一幕 +180）。运行时直接读 CharacterModel.StartingHp
        Hp = new[] { 80, 80, 80, 80 },
        HandSize = new[] { 5, 5, 6, 6 },
        // 第一幕：用户 2026-10-23 设计的「愤怒战」（Core/IroncladAngerScript.cs）
        //   遗物 燃烧之血 / 涅奥的祝福 / 锚 / 卡戎之灰；进阶 8 升坚毅 + 奥利哈钢，进阶 9 升烙印。
        //   特殊效果「群情激奋」：她打出愤怒 → 所有玩家的弃牌堆各得一张复制品；
        //                         玩家打出愤怒 → 她本回合失去 1 点力量（黑暗镣铐的 debuff）。
        DeckByAct = new List<Type>?[]
        {
            IroncladAngerScript.Deck(),
            BleedIroncladScript.Deck(),      // 第二幕：放血战（用户 2026-10-27 设计）
            VulnIroncladScript.Deck(),   // 第三幕：**易伤战**（用户 2026-10-24）
            VulnIroncladScript.Deck(),   // 终幕沿用第三幕
        },
        RelicsByAct = new List<Type>?[]
        {
            IroncladAngerScript.Relics(),                                            // 愤怒战
            // 二层「铁甲战士」还没有自己的剧本（贪心 AI），遗物只有这两件 + 涅奥的祝福。
            BleedIroncladScript.Relics(),                                          // 放血战
            VulnIroncladScript.Relics(),                                             // 易伤战
            VulnIroncladScript.Relics(),
        },
        ScriptByAct = new BossScript?[]
        {
            IroncladAngerScript.Build(), BleedIroncladScript.Build(), VulnIroncladScript.Build(), null,
        },
        // 三层铁甲战士的**第二套设计「巨石战」**（用户 2026-10-27；第一套是「易伤战」）。
        // 与三层静默猎手（刀猎 / 炼药猎）同一套机制：以**房间遭遇**为准，拿不到遭遇才按种子 50/50。
        VariantsByAct = new BossVariant?[]
        {
            // ★ 一层铁甲战士的**第二套设计「打击战」**（Key `IRONCLAD_STRIKE`，用户 2026-11-07）。
            //   特殊效果「痛击」见 Powers/BossBashPower.cs，剧本见 Core/IroncladStrikeScript.cs。
            new BossVariant
            {
                Key = "IRONCLAD_STRIKE",
                Enabled = Core.BossLineups.StrikeActive,
                Deck = Core.IroncladStrikeScript.Deck(),
                Relics = Core.IroncladStrikeScript.Relics(),
                Script = Core.IroncladStrikeScript.Build(),
                SpecialLoc = "IRONCLAD_BOSS.bash",
            // 2026-11-13（恐惧模式）：同名「痛击」，每张「打击」牌加成 +1
            SpecialLocDread = "IRONCLAD_BOSS.bash_dread",
                SpecialPower = typeof(Powers.BossBashPower),
                // 用户 2026-11-07：进阶 8 = 升级岩石铠甲 + 获得护喉甲；进阶 9 = 升级完美打击、预备打击
                AscensionUpgrades = new List<(int, Type)>
                {
                    (8, typeof(MegaCrit.Sts2.Core.Models.Cards.StoneArmor)),
                    (9, typeof(MegaCrit.Sts2.Core.Models.Cards.PerfectedStrike)),
                    (9, typeof(MegaCrit.Sts2.Core.Models.Cards.SetupStrike)),
                },
                AscensionRelics = new List<(int, Type)>
                {
                    (8, typeof(MegaCrit.Sts2.Core.Models.Relics.Gorget)),
                },
            },
            // 二层铁甲战士的**第二套设计「杂耍战」**（用户 2026-11-02；第一套是「放血战」）。
            // 特殊效果「**燃烧契约**」：杂耍生成的攻击牌获得「虚无 + 消耗」——
            // 拦掉原版杂耍的复制（Patches/JugglingNoClonePatch），改由剧本提前把复制牌
            // 摆进她的手牌并加上这两个关键字（ScriptCard.JugglingCopy），
            // 回合结束由「惊逃」自动打出（Core/StampedePlays.cs）。
            new BossVariant
            {
                Key = "IRONCLAD_JUGGLER",
                Enabled = Core.BossLineups.JugglerActive,
                Deck = Core.JugglerIroncladScript.Deck(),
                Relics = Core.JugglerIroncladScript.Relics(),
                Script = Core.JugglerIroncladScript.Build(),
                SpecialLoc = "IRONCLAD_BOSS.pact",
    // 2026-11-13（恐惧模式）：同名「燃烧契约」，恐慌版额外让玩家的打击牌加成他的完美打击
    SpecialLocDread = "IRONCLAD_BOSS.pact_dread",
                SpecialPower = typeof(Powers.BossBurningPactPower),
                // 进阶（用户 2026-11-02，v0.2.321 削弱后重排）：8 = 升级无惧疼痛、**邪眼**；
                // 9 = 升级**完美打击**、彼岸咆哮（原来的预备打击/踩踏已从剧本下线）。
                AscensionUpgrades = new List<(int, Type)>
                {
                    (8, typeof(FeelNoPain)),
                    (8, typeof(EvilEye)),
                    (9, typeof(PerfectedStrike)),
                    (9, typeof(HowlFromBeyond)),
                },
            },
            new BossVariant
            {
                Key = "IRONCLAD_BOULDER",
                Enabled = Core.BossLineups.BoulderActive,
                Deck = BoulderIroncladScript.Deck(),
                Relics = BoulderIroncladScript.Relics(),
                Script = BoulderIroncladScript.Build(),
                SpecialLoc = "IRONCLAD_BOSS.boulder",
    // 2026-11-13（恐惧模式）：同名「原始力量」，巨石加成翻倍
    SpecialLocDread = "IRONCLAD_BOSS.boulder_dread",          // 特殊效果「原始力量」
                SpecialPower = typeof(Powers.BossPrimalForcePower),
                // 进阶（用户 2026-10-27 / 2026-11-07）：8 = 升级「无惧疼痛」+ 获得遗物「奥利哈钢」；
                //   9 = 获得遗物「金刚杵」＋升级「彼岸咆哮」（用户 2026-11-07 追加）。
                // 变体自己的表 ⇒ 不会漏到同层的「易伤战」身上。
                AscensionUpgrades = new List<(int, Type)>
                {
                    (8, typeof(FeelNoPain)),
                    (9, typeof(HowlFromBeyond)),
                },
                AscensionRelics = new List<(int, Type)>
                {
                    (8, typeof(Orichalcum)),
                    (9, typeof(Vajra)),
                },
            },
            null,
        },
        SpecialLocByAct = new string?[] { "IRONCLAD_BOSS.anger", "IRONCLAD_BOSS.rending", "IRONCLAD_BOSS.dominate", null },
        SpecialPowerByAct = new Type?[]
        {
            typeof(Powers.IroncladRagePower), typeof(Powers.BossRendingPower), typeof(Powers.DominateWeakPower), null,
        },
        // 2026-11-13（恐惧模式）：第一幕「愤怒战」用同名文案，效果 = 额外带「奥利哈钢」
        SpecialLocDreadByAct = new string?[]
        {
            "IRONCLAD_BOSS.anger_dread", "IRONCLAD_BOSS.rending_dread", "IRONCLAD_BOSS.dominate_dread", null,
        },
        // 让她的遗物真的收到战斗内钩子（卡戎之灰：消耗牌→3 伤；奥利哈钢：回合结束无格挡→+6 格挡）。
        // 影子 Player 的遗物默认收不到这些钩子，需要 Patches/BossRelicHookBridge 手动补跑。
        FireBossRelicHooks = true,
        // 进阶（用户设计）：
        //   · 第一幕（愤怒战）：8 = 升级坚毅 + 获得护喉甲；9 = 升级烙印
        //     （2026-10-24 用户削弱：进阶 8 的奥利哈钢 → **护喉甲**）；
        //   · 第三幕（易伤战，2026-10-25 大改版）：8 = 升级岩石铠甲 + **获得护喉甲**；9 = 升级主宰。
        AscensionUpgradesByAct = new List<(int, int, Type)>
        {
            (8, 1, typeof(TrueGrit)),
            (9, 1, typeof(Brand)),
            // 第二幕「放血战」（用户 2026-10-27）：8 = 血墙升级。
            // ⚠ 2026-10-28 第二次削弱：绯红披风已从剧本/卡组下线 ⇒ 那一条也已去掉（没有那张牌可升）。
            // ⚠ 2026-10-28 第三次削弱（用户：「进阶9不再升级撕裂，改为升级烙印和突破」→ 再改「进阶9不再升级突破，其它不动」）：
            //   撕裂保持 1 层（进阶不再变强，正是要的效果），进阶 9 **只升「烙印」**，突破不升。
            (8, 2, typeof(BloodWall)),
            (9, 2, typeof(Brand)),
            (8, 3, typeof(StoneArmor)),
            (9, 3, typeof(Dominate)),
        },
        AscensionRelicsByAct = new List<(int, int, Type, Type?)>
        {
            (8, 1, typeof(Gorget), null),   // 护喉甲：战斗开始获得 4 层覆甲（原为奥利哈钢）
            (8, 3, typeof(Gorget), null),   // 易伤战进阶 8：护喉甲
        },
        // 低语耳环那句「这样才对」：`SayFirstTurnLine` 会先检查她身上**真的有没有**这件遗物
        // ⇒ 只有带低语耳环的「易伤战」（三层）会说，愤怒战/二层的铁甲战士不会。
        FirstTurnLine = ("relics", "WHISPERING_EARRING.approval"),
        Priority = new List<Type>
        {
            // 能力牌先落地
            typeof(DemonForm), typeof(Cruelty), typeof(Dominate),
            typeof(Barricade), typeof(Juggernaut), typeof(Inflame),
            // 铺易伤
            typeof(Tremble), typeof(Taunt), typeof(Bash), typeof(Thunderclap),
            typeof(Uppercut), typeof(Break),
            // 收益
            typeof(Bully),
            // 基础输出
            typeof(TwinStrike), typeof(Bludgeon), typeof(StrikeIronclad),
            // 防御最后
            typeof(Impervious), typeof(IronWave), typeof(DefendIronclad),
        },
        // 巨像的实现在「敌方回合结束时递减」（ColossusPower.AfterSideTurnEnd 里写死 side == Enemy）。
        // 玩家在自己回合打出时正好撑过玩家回合 + 整个敌方回合；但 Boss 是在自己回合末尾打出，
        // 下一秒敌方回合就结束 → 立刻到期，玩家的攻击完全没被减伤。这类「本回合」自保牌不要给 Boss 用。
        SkipCards = new List<Type> { typeof(Colossus) },

        // ★ 2026-11-29（用户转述的粉丝投稿）：三层 3 号的**第三套**铁甲战士设计「**添柴战**」
        //   （Key `IRONCLAD_EMBER`，设计原稿 docs/plans/boss-ironclad-ember.md，§1 是唯一权威）。
        //
        //   一幕只能挂一套 `VariantsByAct`（三层那个下标 2 已经是「巨石战」）⇒ 第三套必须挂在这里：
        //   判定顺序 = 先 `VariantsByAct[2]`（巨石战 / 易伤战），再按本表顺序，取第一个 `Enabled()` 为真的。
        //   特殊效果「灰烬之灵」= `Powers/EmberSpiritPower`：
        //     你消耗堆里的每一张牌都会让她的「灰烬打击」多打（普通 +1 / 恐惧 +3，恐惧版与卡面原本的 +3 一致）；
        //   剧本 = `Core/EmberIroncladScript.cs`（9 回合，之后 7～9 循环）。
        ExtraVariants = new Dictionary<int, List<BossVariant>>
        {
            [2] = new List<BossVariant>
            {
                new BossVariant
                {
                    Key = "IRONCLAD_EMBER",
                    Enabled = Core.BossLineups.EmberActive,
                    Deck = Core.EmberIroncladScript.Deck(),
                    Relics = Core.EmberIroncladScript.Relics(),
                    Script = Core.EmberIroncladScript.Build(),
                    SpecialLoc = "IRONCLAD_BOSS.ember",              // 特殊效果「灰烬之灵」
                    SpecialLocDread = "IRONCLAD_BOSS.ember_dread",   // 恐惧版（每张 +3）
                    SpecialPower = typeof(Powers.EmberSpiritPower),
                    // 进阶 8 的两条是**同一张牌写两次** —— 与「升级所有岩石铠甲（2 张）」等价；
                    //   按类型升级本来就会把卡组/剧本里所有岩石铠甲一起升级，写两遍是为了让
                    //   wiki / 能力面板的进阶名单如实显示两条（用户风格：一条一张）。
                    AscensionUpgrades = new List<(int, Type)>
                    {
                        (8, typeof(StoneArmor)),
                        (8, typeof(StoneArmor)),
                    },
                    // 进阶 9 的遗物：**遗忘之魂**（`ForgottenSoul`）。
                    // ★ v0.2.1015（用户 2026-11-30：「削弱添柴战，进阶 9 改为获得遗忘之魂而非卡戎之灰」）
                    //   ⇒ 以前是「卡戎之灰」（`CharonsAshes`：每消耗一张牌 → 对所有敌人 3 点）。
                    //   遗物钩子仍走 `Patches/BossRelicHookBridge`（本定义的 `FireBossRelicHooks = true` 已开着）。
                    AscensionRelics = new List<(int, Type)>
                    {
                        (9, typeof(ForgottenSoul)),
                    },
                },
            },
        },
    };

    // ───────────────── 其余 4 个角色：框架已就位，卡组待你设计 ─────────────────
    // DeckByAct 全空 → BossLoadout 用该角色起始卡组占位（能打，但没有设计感）。
    // 你只要填 DeckByAct / RelicsByAct，立刻生效。

    public static readonly BossDefinition Silent = new()
    {
        Key = "SILENT_BOSS",
        VisualScene = "silent",
        CharacterType = typeof(MegaCrit.Sts2.Core.Models.Characters.Silent),
        // 基础血量 = 角色起始血量 70（不按幕递增；逐幕变强只靠涅奥祝福：拾起 +120、每进一幕 +180）
        // 第二幕「涂毒猎」= 70 + 150×2 = 370
        Hp = new[] { 70, 70, 70, 70 },
        Energy = new[] { 3, 3, 3, 4 },
        HandSize = new[] { 5, 5, 6, 6 },
        // ★ 2026-12-04（用户：「猎人的台词全是『……』最简单，先搞这个」）：
        //   她打出这 7 张牌时各说一句「……」。语气依据见 docs/plans/ancients-dialogue.md §4.2
        //   （官方里她 9 段对话有 6 段台词就是一个「……」，其余是舞台指示）。
        //   entry = 卡牌 entry（`飞镖 FLECHETTES` / `连续反弹 RICOCHET` / `回响斩击 ECHOING_SLASH` /
        //   `华丽收场 GRAND_FINALE` / `谋杀 MURDER` / `刀扇 FAN_OF_KNIVES` / `终结技 FINISHER`）；
        //   升级版与本体共用 entry ⇒ 不用单列。
        CardPlayLines = new Dictionary<string, (string, string)>(StringComparer.Ordinal)
        {
            ["FLECHETTES"] = ("monsters", "SILENT_BOSS.line.silence"),
            ["RICOCHET"] = ("monsters", "SILENT_BOSS.line.silence"),
            ["ECHOING_SLASH"] = ("monsters", "SILENT_BOSS.line.silence"),
            ["GRAND_FINALE"] = ("monsters", "SILENT_BOSS.line.silence"),
            ["MURDER"] = ("monsters", "SILENT_BOSS.line.silence"),
            ["FAN_OF_KNIVES"] = ("monsters", "SILENT_BOSS.line.silence"),
            ["FINISHER"] = ("monsters", "SILENT_BOSS.line.silence"),
        },
        // 「瓶中精灵」救了她一命之后的一句（用户 2026-12-04 的第二条触发时机；
        // 只有炼药猎的初始药水里带这瓶药，见 Core/SilentBrewerScript.InitialPotions）。
        FairySavedLine = ("monsters", "SILENT_BREWER.line.fairy"),
        // 第一幕：**奇巧猎**（用户 2026-10-26 晚设计，奇巧/弃牌轴，剧本见 Core/SilentSlyScript.cs）
        // 第二幕：涂毒猎（毒流，剧本见 Core/SilentPoisonScript.cs）
        // 第三幕：刀猎（小刀流，剧本见 Core/SilentScript.cs；能量由剧本逐回合写死 2）
        DeckByAct = new List<Type>?[]
        {
            SilentSlyScript.Deck(), SilentPoisonScript.Deck(), SilentScript.Deck(), null,
        },
        RelicsByAct = new List<Type>?[]
        {
            SilentSlyScript.Relics(), SilentPoisonScript.Relics(), SilentScript.Relics(), null,
        },
        ScriptByAct = new BossScript?[]
        {
            SilentSlyScript.Build(), SilentPoisonScript.Build(), SilentScript.Build(), null,
        },
        // 第一幕「奇巧猎」的被动（速行者）：她的抽牌卡要**真的抽**，
        // 抽完再把新进手牌放回抽牌堆顶（手牌仍等于剧本）。见 BossDefinition.KeepsScriptedHandByAct。
        KeepsScriptedHandByAct = new[] { true, false, false, false },
        // 特殊效果按幕区分：
        //   · 第一幕「奇巧猎」= 命运同担（她每回合第 1 次弃牌 → 让**被你锁定的玩家**获得「命运同担」层数；
        //     可叠加，层数 = 该玩家下回合开始时按层数弃牌；普通 1 层 / 恐惧 2 层）；
        //   · 第三幕「刀猎」= 袖里乾坤；
        //   · 第二幕「涂毒猎」= 带毒刺击（中毒改成玩家回合结束结算、可格挡，未格挡伤害转移 1 点中毒给她）。
        SpecialLocByAct = new string?[] { "SILENT_BOSS.sly", "SILENT_BOSS.special_act2", "SILENT_BOSS.special", null },
        // 2026-11-14（用户改口径）：第一幕「命运同担」改成**可叠加** —— 普通模式每次给 1 层、
        //   恐惧模式每次给 2 层（层数 = 你下回合开始时按层数弃牌），图标借用「抑制」那个。
        // 2026-11-13（恐惧模式）：第三幕「刀猎·袖里乾坤」= 每次塞 4 张小刀（正常 3 张）
        // ★★ v0.2.1158（用户 2026-12-09，最终定稿）：「涂毒猎恐惧增强：第六回合的狩猎换成触媒，
        //   **特殊效果与普通模式保持一致**」⇒ 第二幕那一格置 null（`SpecialLocForAct` 会回落到
        //   普通版的 `SILENT_BOSS.special_act2`）。恐惧版的强化变成剧本里的那一张牌
        //   （`Core/SilentPoisonScript` 的 `Resolve`），不再是「中毒结算两次」。
        //   ★★ v0.2.1529（用户 2026-12-21）：恐惧版强化改成「**升级毒雾** + **第 7 回合的蜃景 → 触媒+**」
        //   （不再动第 6 回合的狩猎）⇒ 见 `DreadUpgradesByAct` 与 `SilentPoisonScript.Resolve`。
        // ★★ v0.2.1552（用户 2026-12-22）：「涂毒猎特殊效果在恐惧模式下的描述**增加 1 条**
        //   『她的毒雾已升级，并且蜃景被替换成了触媒+。』」⇒ 第二幕那一格不再是 null，
        //   指向新键 `SILENT_BOSS.special_act2_dread`（普通版三条 + 那一条）。
        SpecialLocDreadByAct = new string?[]
        {
            "SILENT_BOSS.sly_dread", "SILENT_BOSS.special_act2_dread", "SILENT_BOSS.special_dread", null,
        },
        SpecialPowerByAct = new Type?[]
        {
            typeof(Powers.SharedFatePower), typeof(Powers.PoisonStrikePower), typeof(Powers.SleeveTrickPower), null,
        },
        // 进阶加成（用户设计）：
        //   · **奇巧猎（第一幕）**进阶 8：**中和**升级；进阶 9：**连续反弹**、**铭记死亡**升级
        //     （用户 2026-10-26）；
        //   · 涂毒猎（第二幕）进阶 8：中和升级；进阶 9：**连续反弹**升级 + **获得遗物「异蛇头骨」**
        //     ★★ v0.2.1529（用户 2026-12-21：「**削弱涂毒猎**：第七回合的刀刃之舞改成蜃景、**移除其异蛇头骨**，
        //       进阶 9 改为升级连续反弹和**获得异蛇头骨**（**不再升级毒雾**）」）⇒
        //       「毒雾+」那条升级删掉（改由**恐惧模式**升级毒雾，见 `Silent.DreadUpgradesByAct[1]`），
        //       异蛇头骨从常备遗物挪到进阶 9 的 `AscensionRelicsByAct` 那一行。
        //   · 刀猎（第三幕）进阶 8：**中和升级**（用户 2026-10-25 削弱：原来是「多一件遗物 风的女儿」，
        //     现在中和在剧本里是未升级的，进阶 8 才升；风的女儿**不再出现**）；
        //                 进阶 9：斗篷与匕首、隐秘匕首、刀刃之舞升级
        // 必须**按幕**配：中和在两套卡组里都有，不分幕会漏到刀猎身上。
        AscensionUpgradesByAct = new List<(int, int, Type)>
        {
            (8, 1, typeof(Neutralize)),          // 奇巧猎：进阶 8 中和+
            (9, 1, typeof(Ricochet)),            // 奇巧猎：进阶 9 连续反弹+
            (9, 1, typeof(FlickFlack)),          // 奇巧猎：进阶 9 翻越撑击+（2026-11-07 用户：铭记死亡已移除）
            (8, 2, typeof(Neutralize)),
            (9, 2, typeof(Ricochet)),
            // ★ v0.2.1529：涂毒猎进阶 9 **不再升级毒雾**（毒雾改由恐惧模式升级）
            (8, 3, typeof(Neutralize)),
            (9, 3, typeof(CloakAndDagger)),
            (9, 3, typeof(HiddenDaggers)),
            (9, 3, typeof(BladeDance)),
        },
        // ⚠ 刀猎（第三幕）原来进阶 8 会多给一件「风的女儿」（插在钗前面）；用户 2026-10-25 把进阶 8
        //   改成「升级中和」⇒ 这件遗物不再发放，所以这张表里已经没有猎手的条目。
        AscensionRelicsByAct = new List<(int, int, Type, Type?)>
        {
            // ★★ v0.2.1529（用户 2026-12-21）：涂毒猎（二层）进阶 9 获得「异蛇头骨」（每次给敌人中毒 +1 层）。
            //   它以前是常备遗物，这版从 `SilentPoisonScript.Relics()` 里移除了。
            (9, 2, typeof(SneckoSkull), null),
        },
        // ★★ v0.2.1529（用户 2026-12-21）：「**恐惧模式改为升级毒雾**并把第七回合的蜃景替换为触媒+
        //   （不再替换狩猎）」⇒ 第二幕（下标 1）恐惧模式升级「毒雾」。
        //   （`DreadUpgradeTypesFor`：只有变体自己没填 `DreadUpgrades` 时才用这张表 ——
        //     本幕的蛇眼猎变体没填，所以涂毒猎 / 蛇眼猎都会走这条；蛇眼猎卡组里没有毒雾 ⇒ 自然空转。）
        DreadUpgradesByAct = new List<Type>?[]
        {
            null, new List<Type> { typeof(NoxiousFumes) }, null, null,
        },
        // 三层静默猎手的**第二套设计「炼药猎」**（群友投稿、用户 2026-10-25 实验）：
        //   刀猎 / 炼药猎 **50/50**，由「本局种子 + salt」定（`BossLineups.SilentBrewerAt3`，两端一致）。
        //   特殊效果「调制」= 8 个药水栏位 + 战斗中使用药水。HealPerPotion 原本是 5（每瓶回 5 血），
        //   **用户 2026-10-26 要求削弱：去掉「喝药回血」这一条** ⇒ 现在填 0（回血代码保留在
        //   BossPotions.HealAfterPotionAsync，填 >0 就能一键恢复）。
        VariantsByAct = new BossVariant?[]
        {
            // ⚠ 下标 = **幕下标（0 起）**：0 = 一层、1 = 二层、2 = 三层。
            //   v0.2.340（用户 2026-11-03 实测 `fight SILENT_SNECKO_BOSS_ENCOUNTER` 打出来的却是涂毒猎）：
            //   v0.2.337 加「蛇眼猎」时把这一项**插到了数组最前面**（= 一层），
            //   于是二层等于没有变体（退回主设计 = 涂毒猎），而「炼药猎」也被挤到了下标 3（= 四层）。
            //   现在按幕摆正，并加上注释免得下次再插错位置。
            // ★ 一层静默猎手的**第二套设计「蛇咬猎」**（Key `SILENT_SNAKEBITE`，用户 2026-11-08）。
            //   特殊效果「群蛇形态」见 Powers/BossSnakeFormPower.cs，剧本见 Core/SnakeBiteSilentScript.cs。
            new BossVariant
            {
                Key = "SILENT_SNAKEBITE",
                Enabled = Core.BossLineups.SnakeBiteActive,
                Deck = Core.SnakeBiteSilentScript.Deck(),
                Relics = Core.SnakeBiteSilentScript.Relics(),
                Script = Core.SnakeBiteSilentScript.Build(),
                SpecialLoc = "SILENT_BOSS.snake_form",
        // 2026-11-13（恐惧模式）：同名「群蛇形态」，玩家洗牌塞 3 张蛇咬
        SpecialLocDread = "SILENT_BOSS.snake_form_dread",
                SpecialPower = typeof(Powers.BossSnakeFormPower),
                // 用户 2026-11-08：进阶 8 = 升级残影、逃脱计划；进阶 9 = 升级背刺、飞镖
                AscensionUpgrades = new List<(int, Type)>
                {
                    (8, typeof(Blur)),
                    (8, typeof(EscapePlan)),
                    (9, typeof(Backstab)),
                    (9, typeof(Flechettes)),
                },
            },
            // 二层静默猎手的**第二套设计「蛇眼猎」**（Key `SILENT_SNECKO`，用户 2026-11-03；第一套是「涂毒猎」）。
            // 异蛇之眼轴：卡牌费用随机 —— 原版随机被拦掉，改由剧本逐张写死费用（`ScriptCard.CostThisTurn`）。
            // 特殊效果「计划妥当」：每回合第一次抽到 3 费牌 → 保留（剧本里 `ScriptCard.Retain`）。
            new BossVariant
            {
                Key = "SILENT_SNECKO",
                Enabled = Core.BossLineups.SneckoActive,
                Deck = Core.SnakeEyesSilentScript.Deck(),
                Relics = Core.SnakeEyesSilentScript.Relics(),
                Script = Core.SnakeEyesSilentScript.Build(),
                SpecialLoc = "SILENT_BOSS.well_laid",
        // 2026-11-13（恐惧模式）：同名「计划妥当」，谋杀只要抽牌就加伤
        SpecialLocDread = "SILENT_BOSS.well_laid_dread",
                SpecialPower = typeof(Powers.BossWellLaidPlansPower),
                // 进阶（用户 2026-11-04）：8 = 升级究极防御、闪躲翻滚；9 = 升级匕首雨、冲刺。
                // （升级是**按类型**的 ⇒ 剧本里所有同名牌一起升级。）
                AscensionUpgrades = new List<(int, Type)>
                {
                    (8, typeof(UltimateDefend)),
                    (8, typeof(DodgeAndRoll)),
                    (9, typeof(DaggerSpray)),
                    (9, typeof(Dash)),
                },
            },
            new BossVariant
            {
                Key = "SILENT_BREWER",
                // ★ v0.2.874：进阶从剧本逐张标记搬到这里（单一数据源，wiki 才能自动导出）
                AscensionUpgrades = new List<(int, Type)> { (8, typeof(Neutralize)), (9, typeof(PreciseCut)), (9, typeof(Fisticuffs)) },
                // 以**房间遭遇**为准（控制台 `fight SILENT_BREWER_BOSS_ENCOUNTER` 也才会真的是炼药猎），
                // 拿不到遭遇时才退回按种子 —— 见 BossLineups.BrewerActive 的说明。
                Enabled = Core.BossLineups.BrewerActive,
                Deck = SilentBrewerScript.Deck(),
                Relics = SilentBrewerScript.Relics(),
                Script = SilentBrewerScript.Build(),
                SpecialLoc = "SILENT_BOSS.brewer",   // 特殊效果「调制」
        // 2026-11-13（恐惧模式）：同名「调制」，格挡抵消不消耗格挡
        SpecialLocDread = "SILENT_BOSS.brewer_dread",
                // ★ v0.2.865（用户 2026-11-21：「恐惧模式下炼药猎的群蛇形态还是没有升级」）：
                //   剧本里那张 `SerpentForm` 的注释说「恐惧版的升级改走 BossVariant.DreadUpgrades」，
                //   但这个字段**一直没填** ⇒ 恐惧里她打的仍是未升级的群蛇形态。
                //   现在补上（走 `AppendDreadUpgrades` 运行期通道，卡组与剧本手牌里同名那张都会升级）。
                DreadUpgrades = new List<Type> { typeof(SerpentForm) },
                SpecialPower = typeof(Powers.BrewModPower),
                Potions = SilentBrewerScript.InitialPotions(),
                HealPerPotion = 0,      // 用户 2026-10-26：削弱，去掉「喝药回 5 血」
                PotionSlots = 8,
                // 遗物：`SilentBrewerScript.Relics()` 里第 1 件是蛇之戒指（起始）、
                // 第 2 件固定是「涅奥的祝福」—— 所有 Boss 都这样（用户 2026-10-27 口径），
                // 所以走主定义的 `CarriesNeowBlessing`（默认 true），这里不用单独特判。
            },
            null,
        },
        // ★ 三层静默猎手的**第三套设计「华丽猎」**（Key SILENT_GRAND_FINALE）。
        //   一幕只能放一套 VariantsByAct（下标 2 已给炼药猎），第三套必须挂在 ExtraVariants：
        //   判定顺序 = 先 VariantsByAct 那一套（炼药猎），再按本表顺序；取第一个 Enabled() 为真的。
        //   ★ 2026-12-03 重做：特殊效果「**本能反应**」= Powers/InstinctReactionPower
        //     （你每打出一张攻击牌，她丢 1 张并抽 1 张）；**没有剧本** —— 她走真牌堆
        //     （真抽牌堆/手牌/弃牌堆，玩家能点开看），出牌 AI 见 Core/GrandFinaleSilentBrain.cs。
        ExtraVariants = new Dictionary<int, List<BossVariant>>
        {
            [2] = new List<BossVariant>
            {
                new BossVariant
                {
                    Key = "SILENT_GRAND_FINALE",
                    Enabled = Core.BossLineups.GrandFinaleActive,
                    // ★ 2026-12-03 重做（用户口径见 docs/plans/silent-grand-finale-rework.md）：
                    //   她现在是**真牌堆 Boss** —— 有真的抽牌堆/手牌/弃牌堆（玩家能点开看）、
                    //   每回合真抽、真丢、真打。所以**不给剧本**（`Script` 留空 ⇒ 走
                    //   `BossPiles.Draw` + `GrandFinaleSilentBrain`），也不再拦原版抽牌。
                    Deck = Core.GrandFinaleSilentScript.Deck(),
                    Relics = Core.GrandFinaleSilentScript.Relics(),
                    // ⚠ 这里**不能写 null**：`BossDefinition.ScriptForAct` 是
                    //   `ActiveVariant(act)?.Script ?? ScriptByAct[...]` —— null 会**回落到主设计**，
                    //   也就是三层刀猎的剧本（v0.2.1064 实测：她的手牌变成「余像 / 袖里藏刀」、
                    //   意图全是小刀）。给一个**空的** BossScript：它的 `Turns.Count == 0`
                    //   ⇒ `TurnAt` 返回 null ⇒ 走「无剧本」那条路（真抽牌 + 自己的 AI），
                    //   同时又把回落这条路堵死。
                    Script = new BossScript(),
                    // 特殊效果「本能反应」：战斗开始时你获得 1 层无尽刀刃；你每打出一张攻击牌，
                    // 她丢 1 张并抽 1 张；她每打出华丽收场 ⇒ 三张小刀进所有玩家的弃牌堆
                    // （★ v0.2.1250：**恐惧模式**改成进**抽牌堆顶部**）。
                    SpecialLoc = "SILENT_BOSS.instinct",
                    // ★★★ v0.2.1249（用户 2026-12-14：「**恐惧模式增强**：战斗开始时，**你获得 2 层
                    //   无尽刀刃**」「**恐惧模式不再升级华丽收场**」）⇒ 恐惧版**只**把开局那 1 层
                    //   变成 2 层，其余与普通版一致；`DreadUpgrades` 整条删除（见下面）。
                    SpecialLocDread = "SILENT_BOSS.instinct_dread",
                    SpecialPower = typeof(Powers.InstinctReactionPower),
                    // ★ 2026-12-03：**要打开**这个开关，含义已经变了 —— 不是「不让她抽」，
                    //   而是「**拦掉原版抽牌管线、改由我们自己搬牌**」：原版 `DrawInternal` 对影子玩家
                    //   会抛异常 ⇒ 她的投掷匕首/生存者打出后 CardPlay 永不收尾、整回合卡死、
                    //   抽牌一张都不进手（日志 `⚠ 出牌未完成 6.0s：card=DAGGER_THROW`）。
                    //   `ShadowBossNoDraw.BlockAndCount` 里对华丽猎走 `BossPiles.DrawWithHooks`
                    //   并把真抽到的牌**返回给原版调用方**（逃脱计划要检查「抽到的是不是技能牌」）。
                    BlocksVanillaDraw = true,
                    // ★★★ v0.2.1249（用户 2026-12-14：「**恐惧模式不再升级华丽收场**」）：
                    //   v0.2.1203 起这里挂过 `DreadUpgrades = { typeof(GrandFinale) }`（恐惧版升华丽收场）。
                    //   现在**整条删掉** ⇒ 恐惧模式不再有这条升级；恐惧版的强化改成
                    //   「战斗开始时**2 层**无尽刀刃」（见上面的 `SpecialLocDread` 与
                    //   `InstinctReactionPower.GrantInfiniteBladesAtCombatStart` 里的 `DreadMode.IsActive` 分支）。
                    // ★★★ v0.2.1249（用户 2026-12-14：「**削弱华丽猎**：把**绷带换成斗篷扣**，
                    //   **进阶 8 改为获得绷带而不是升级那几张卡牌**」）：
                    //   · **删掉 `(8, Neutralize) / (8, Untouchable) / (8, Deflect)`** ⇒ 进阶 8 不再升级这三张；
                    //   · 进阶 8 的新奖励 = **遗物「绷带」`ToughBandages`**（见本变体末尾的 `AscensionRelics`）；
                    //   · 进阶 9 **一行不动**（谋杀 / 连续反弹 / 投掷匕首）。
                    //
                    // 进阶（用户 2026-12-03）：8 = 升级中和 / 触不可及 / 偏折。
                    // ★★★ v0.2.1246（用户：「**降级谋杀**，**进阶 9 改为升级谋杀、连续反弹和投掷匕首**
                    //   （不再升级铭记死亡和背刺）」）：
                    //   · 谋杀 **v0.2.1066 的「全难度升级」已撤销**（`GrandFinaleSilentScript.PrepareCard`
                    //     里那段无条件 `UpgradeInternal()` 删了）⇒ 默认是**未升级的谋杀**（3 费；
                    //     升级只降 1 费，反编译 `Murder.OnUpgrade → EnergyCost.UpgradeBy(-1)`）；
                    //   · 进阶 9 = **谋杀 / 连续反弹 / 投掷匕首** 这三张升级；
                    //     `MementoMori`（铭记死亡）与 `Backstab`（背刺）**从进阶升级里移除**（用户口径）。
                    //   ⚠ 落地位置说明：她这一幕是 **ExtraVariants 里的变体**，
                    //     `CharBossMonster.AscensionUpgradeTypes` / `ShadowPlayerFactory.ShouldUpgradeForAscension`
                    //     对「本幕由变体接管」走的是**变体自己的 `AscensionUpgrades`**，
                    //     主定义 `AscensionUpgradesByAct` 里第三幕那几行（中和 / 斗篷与匕首 / 隐秘匕首 /
                    //     刀刃之舞）**对她一行都不生效**（那是刀猎的）。所以改这里才是改她。
                    AscensionUpgrades = new List<(int, Type)>
                    {
                        (9, typeof(Murder)),
                        (9, typeof(Ricochet)),
                        (9, typeof(DaggerThrow)),
                    },
                    // ★★★ v0.2.1249：进阶 8 的奖励遗物 = **绷带 `ToughBandages`**
                    //   （「你每在你的回合丢弃一张牌，获得 3 点格挡」）。A8 以下她带的是**斗篷扣**
                    //   `CloakClasp`（`GrandFinaleSilentScript.Relics()`）。
                    //   ⚠ 绷带那条「影子玩家补跑」（`BossPiles.GrantBandagesBlock`）**保留着**：
                    //     原版 `ToughBandages` 只在「她自己那一侧行动时」给格挡，而她的弃牌几乎全在
                    //     玩家回合里（「本能反应」）⇒ 不补的话 A8 发的就是一件空遗物。
                    //     它按「身上真有 `ToughBandages`」判断 ⇒ A8 以下自动落空、A8 起自动生效。
                    AscensionRelics = new List<(int, Type)>
                    {
                        (8, typeof(ToughBandages)),
                    },
                },
            },
        },
    };

    public static readonly BossDefinition Defect = new()
    {
        Key = "DEFECT_BOSS",
        VisualScene = "defect",
        CharacterType = typeof(MegaCrit.Sts2.Core.Models.Characters.Defect),
        // 基础血量 = 角色起始血量 75（不按幕递增）；三层 = 75 + 120 + 180 + 180 = 555
        // 能量 3 = 定义 3 + 遗物(祝福-1、低语耳环+1)
        Hp = new[] { 75, 75, 75, 75 },
        // ★★ v0.2.1531（用户 2026-12-21，重做黑球机）：「天选芝士…你把故障机器人的血上限 +7…再加个梨，
        //   血上限再额外 +10」⇒ 第 1 幕（黑球机）额外 **+17** 最大生命值：
        //   75 + 17（芝士 7 + 梨 10）+ 涅奥的祝福 120 = **212**。
        //   `Hp[]` 数组只能表达「相对第 1 幕的增量」，所以走新加的 `RelicHpByAct`（变体接管时不算 ⇒ 电球机不吃）。
        RelicHpByAct = new[] { 17, 0, 0, 0 },
        Energy = new[] { 3, 4, 3, 5 },
        HandSize = new[] { 5, 5, 6, 6 },
        // 物理机第 4/8 回合的「超越光速」会抽 1 张牌，而剧本已经把「抽上来的那张」写好了
        // ⇒ 拦掉原版抽牌（用户 2026-10-24：「你把原版的抽牌和野性的回手都拦了吧，都用我已经写好的」）。
        BlocksVanillaDraw = true,
        // 第一幕：**黑球机**（暗黑充能球轴，剧本见 Core/DarkOrbBossScript.cs；用户 2026-10-26）
        // 第二幕：**物理机**（爪击 / 0 费牌轴，剧本见 Core/ClawDefectScript.cs）
        // 第三幕：能力机（剧本见 Core/DefectScript.cs）
        DeckByAct = new List<Type>?[]
        {
            DarkOrbBossScript.Deck(), ClawDefectScript.Deck(), DefectScript.Deck(), null,
        },
        RelicsByAct = new List<Type>?[]
        {
            DarkOrbBossScript.Relics(), ClawDefectScript.Relics(), DefectScript.Relics(), null,
        },
        ScriptByAct = new BossScript?[]
        {
            DarkOrbBossScript.Build(), ClawDefectScript.Build(), DefectScript.Build(), null,
        },
        // 特殊效果按幕区分：
        //   · 第一幕「黑球机」= ★★ v0.2.1531 **重做**：旧的「冷却剂」整条删掉，换成「**群起攻之**」
        //     （3 只双尾鼠为了她那块天选芝士来帮玩家；玩家身上也有天选芝士 ⇒ 她倒下后它们转过来打玩家）。
        //     实现见 `Powers/BossRatPackPower.cs`，文案键 `DEFECT_BOSS.rats`。
        //   · 第二幕「物理机」= 人工合成（战斗开始时获得 3 层人工制品）
        //   · 第三幕「能力机」= 偏差认知
        SpecialLocByAct = new string?[]
        {
            "DEFECT_BOSS.rats", "DEFECT_BOSS.synthesis", "DEFECT_BOSS.special", null,
        },
        SpecialPowerByAct = new Type?[]
        {
            typeof(Powers.BossRatPackPower), typeof(Powers.SynthesisPower), typeof(Powers.DeviationPower), null,
        },
    // ★ 2026-11-13（用户「恐惧模式的提升」）：恐惧版特殊效果（**名字与正常模式相同**、效果更强）。
    //   已做：第二幕 物理机「人工合成」= 人工制品 3 → **5** 层；未填的槽位自动退回正常模式那一份
    //   （见 BossDefinition.SpecialLocForAct / SpecialPowerForAct 里的 DreadMode.IsActive 分支）。
    // ★★ v0.2.1531（用户 2026-12-21）：「**进阶和恐惧提升暂时不做**，我先看看强度」⇒
    //   第一幕黑球机的恐惧槽位清空（回落到普通那份文案 / 那颗 power），恐惧升级表也照旧是空的。
    SpecialLocDreadByAct = new string?[]
    {
        null, "DEFECT_BOSS.synthesis_dread", "DEFECT_BOSS.special_dread", null,
    },
    SpecialPowerDreadByAct = new Type?[]
    {
        null, typeof(Powers.SynthesisDreadPower), null, null,
    },
    DreadUpgradesByAct = new List<Type>?[]
    {
        null, null, null, null,
    },
        // 进阶加成（用户设计）：
        //   · 第一幕（黑球机）：★★ v0.2.1531 重做后**暂时没有任何进阶提升**（用户「进阶和恐惧提升暂时不做」）
        //     ⇒ 旧的两条（进阶 8 遗物「不安油灯」、进阶 9 升级「趁势打击」）已删除；
        //     「趁势打击」这张牌本身也已不在新卡组里（见 Core/DarkOrbBossScript.cs）。
        //   · 第二幕（物理机）：进阶 8 升级「启动流程」「充电」；进阶 9 升级「冷却剂」「一心化万」「超能光束」
        //     （数据磁盘已改成常备遗物，不再是进阶奖励；爪击也不再在进阶 9 升级）；
        //   · 第三幕（能力机）：进阶 8 充电、究极防御、高速脱离升级；进阶 9 多一件「数据磁盘」。
        AscensionUpgradesByAct = new List<(int, int, Type)>
        {
            // ★ v0.2.1542（用户 2026-12-22）黑球机（第一幕）的进阶回来了：
            //   · 进阶 8 = 升级**启动流程** ＋ **所有「充电」**（按类型升 ⇒ 剧本里 1/6/8/10 回合那几张全升）；
            //   · 进阶 9 = 升级**第 2、7 回合的「分离」** —— 这条**不是**按类型（按类型会把 3/9 回合那张
            //     也一起升），走剧本里按张的 `UpgradeMinAscension: 9`（见 Core/DarkOrbBossScript.cs）。
            (8, 1, typeof(BootSequence)),
            (8, 1, typeof(ChargeBattery)),
            (8, 2, typeof(BootSequence)),
            (8, 2, typeof(ChargeBattery)),
            (9, 2, typeof(Coolant)),
#if STS2_111
            (9, 2, typeof(OneForAll)),                                  // 一心化万（111 独有的能力牌）
#endif
            (9, 2, typeof(Hyperbeam)),
            (8, 3, typeof(ChargeBattery)),
            (8, 3, typeof(UltimateDefend)),
            (8, 3, typeof(BoostAway)),
        },
        AscensionRelicsByAct = new List<(int, int, Type, Type?)>
        {
            // ★★ v0.2.1531（用户 2026-12-21）：「黑球机重做…进阶和恐惧提升暂时不做」⇒
            //   原来那条 `(8, 1, UnsettlingLamp)`（进阶 8 获得「不安油灯」）**已删除**。
            (9, 3, typeof(DataDisk), null),   // 能力机（三层）：进阶 9
        },
        // 第一回合出完牌后说一句低语耳环的「这样才对」（红字 + 抖动，气泡紫色）
        // ⚠ v0.2.1090（用户）：三层能力机的遗物从低语耳环换成了天鹅绒颈圈 ⇒ 现在**没有**任何
        //   故障机器人身上有低语耳环，这一句自然不会再触发（`SayFirstTurnLine` 会查遗物）。
        //   别的角色（易伤战等）仍带低语耳环，照旧会说。
        FirstTurnLine = ("relics", "WHISPERING_EARRING.approval"),
        // ★ 2026-12-04（用户）：「故障机器人说的话就全都用 16 进制（就像多人时催促的那一条），并且抖动」。
        //   编码法与官方那条 `DEFECT.banter.alive.endTurnPing` 完全一致：
        //   每 4 个 ASCII 字节一组、写成 `0xXXXXXXXX`、组间空格、整串外面套 `[jitter]`（抖动）。
        //   文案里**不翻译**（机器语言），16 个语言目录放的是同一串。
        //   编码/校验脚本：`.tmp/mk-hex.mjs`（`node .tmp/mk-hex.mjs` 会把每句解码回来核对）。
        //   ⚠ 因为故障机器人三幕是**三套不同设计**，这里按幕挂（变体还可以再覆盖，见 CardPlayLinesForAct）：
        CardPlayLinesByAct = new Dictionary<string, (string, string)>?[]
        {
            // 一层 黑球机：它也打「冰川」×2，而多人换牌里 **第一幕** 那条 `(0, DefectBoss, Glacier, Hibernate)`
            //   同样把她的冰川换成「休眠」⇒ 两句共用同一条台词（v0.2.1091 用户指出：
            //   「我记得黑球机多人也会把冰川换休眠啊」——确实，`MultiplayerCardSwap.Table` 里
            //   幕下标 0 和 2 各有一条，上一版我只挂了第三幕）。
            new Dictionary<string, (string, string)>(StringComparer.Ordinal)
            {
                ["GLACIER"] = ("monsters", "DEFECT_BOSS.line.freeze_protect"),
                ["HIBERNATE"] = ("monsters", "DEFECT_BOSS.line.freeze_protect"),
            },
            // 二层 物理机 —— 超能光束 ⇒ OVERLOAD（**故意坏了 2 处**：R→NUL、A→'4'）
            new Dictionary<string, (string, string)>(StringComparer.Ordinal)
            {
                ["HYPERBEAM"] = ("monsters", "DEFECT_BOSS.line.overload"),
            },
            // 三层 能力机
            new Dictionary<string, (string, string)>(StringComparer.Ordinal)
            {
                // 第 1 回合打「偏差认知+」⇒ I AM THE MOST POWERFUL CHARACTER
                //（梗：1 代「偏差认知」的测试画风是他列了张尖塔强度表、把自己排第一）
                ["BIASED_COGNITION"] = ("monsters", "DEFECT_BOSS.line.i_am_the_most_powerful"),
                // 缓冲 ⇒ PROTECT
                ["BUFFER"] = ("monsters", "DEFECT_BOSS.line.protect"),
                // 冰川 / 休眠 ⇒ FREEZE PROTECT（多人换牌会把她的「冰川」换成「休眠」，两句共用）
                ["GLACIER"] = ("monsters", "DEFECT_BOSS.line.freeze_protect"),
                ["HIBERNATE"] = ("monsters", "DEFECT_BOSS.line.freeze_protect"),
            },
        },
        VariantsByAct = new BossVariant?[]
        {
            // ★ 一层故障机器人的**第二套设计「电球机」**（Key `DEFECT_THUNDER`，用户 2026-11-05）：
            //   闪电球 / 集中轴；特殊效果「引雷针」见 Powers/BossLightningRodPower.cs，
            //   剧本见 Core/DefectThunderScript.cs。
            new BossVariant
            {
                Key = "DEFECT_THUNDER",
                Enabled = Core.BossLineups.ThunderActive,
                Deck = Core.DefectThunderScript.Deck(),
                Relics = Core.DefectThunderScript.Relics(),
                Script = Core.DefectThunderScript.Build(),
                // ★ v0.2.842：同上 —— 恐惧版的「暴风雨升级」必须在运行期判，不能在 Build() 里
                DreadUpgrades = new List<Type> { typeof(Tempest) },
                SpecialLoc = "DEFECT_BOSS.thunder",
                SpecialPower = typeof(Powers.BossLightningRodPower),
        // 2026-11-13 (dread): 同名「引雷针」，5 张牌 -1 集中且每回合 1 次
        SpecialLocDread = "DEFECT_BOSS.thunder_dread",
                // 用户 2026-11-05：进阶 8 = 升级缓冲、充电；进阶 9 = 升级扫荡射线、集中打击。
                AscensionUpgrades = new List<(int, Type)>
                {
                    (8, typeof(MegaCrit.Sts2.Core.Models.Cards.Buffer)),
                    (8, typeof(ChargeBattery)),
                    (9, typeof(SweepingBeam)),
                    (9, typeof(FocusedStrike)),
                },
                // ★ 2026-12-04（用户：「我记得电球机也会打缓冲吧」—— 确实，`DefectThunderScript` 第 69 行
                //   就打出「缓冲」，卡组里还有两张）⇒ 打出「缓冲」时说那句 PROTECT 的十六进制。
                //   ⚠ 上一版漏了：我当时用 `typeof(Buffer)` 搜，而这里（以及能力机）写的是**全限定**
                //   `MegaCrit.Sts2.Core.Models.Cards.Buffer` ⇒ 搜不到。以后查卡归属一律按裸类名搜。
                CardPlayLines = new Dictionary<string, (string, string)>(StringComparer.Ordinal)
                {
                    ["BUFFER"] = ("monsters", "DEFECT_BOSS.line.protect"),
                },
            },
            // ⚠ 下标 = **幕下标（0 起）**：0 = 第一幕（电球机，上面那段）、1 = 第二幕、2 = 第三幕。
            //   ★ v0.2.447（用户 2026-11-06「怎么还是打能力机？」）—— 又是同一个坑：
            //   加「电球机」时我在这一项前面多写了一个 `null,`，于是「事件机」被挤到下标 3（= 第四幕），
            //   `VariantsForAct(2)` 读到的是 `VariantsByAct[2] == null` ⇒ 事件机**连判定都不会被问**，
            //   三层故障永远落回主设计（能力机）。静默猎手那边 v0.2.337 犯过一模一样的错。
            //   现在只有**一个** null（第二幕 = 物理机没有备选设计），事件机回到下标 2。
            // ★ 二层故障机器人的**第二套设计「彩虹机」**（Key `DEFECT_RAINBOW`，用户 2026-11-07）：
            //   充能球 / 集中轴；特殊效果「彩虹」见 Powers/BossRainbowPower.cs，
            //   剧本见 Core/DefectRainbowScript.cs。
            new BossVariant
            {
                Key = "DEFECT_RAINBOW",
                Enabled = Core.BossLineups.RainbowActive,
                Deck = Core.DefectRainbowScript.Deck(),
                Relics = Core.DefectRainbowScript.Relics(),
                Script = Core.DefectRainbowScript.Build(),
                // v0.2.1713（用户 2026-12-27：「彩虹机好像还是会抽牌？拦掉其原版的抽牌」）——
                // 剧本第 7 / 12 回合的「编译冲击」（每有一种充能球抽 1 张）本来会把牌抽进她的手牌，
                // 冲掉剧本摆好的那几张。她的设计稿（`DefectRainbowScript` 第 19 行）早就写着
                // 「拦掉原版的抽牌、捞牌」，只是这一条一直没打开（而且变体没写 = 把主定义那条也取消了）。
                BlocksVanillaDraw = true,
                SpecialLoc = "DEFECT_BOSS.rainbow",
        // ★ 恐惧模式：同名「彩虹」，每 5 球 +2 集中（Power 内部按 DreadMode.IsActive 判定）
        SpecialLocDread = "DEFECT_BOSS.rainbow_dread",
                SpecialPower = typeof(Powers.BossRainbowPower),
                // 用户 2026-11-07：进阶 8 = 升级启动流程、冷却剂；
                // 用户 2026-11-08 改：进阶 9 = 升级**冰雹风暴、雷霆**（原来是「冰雹风暴、同步」）。
                AscensionUpgrades = new List<(int, Type)>
                {
                    (8, typeof(BootSequence)),
                    (8, typeof(Coolant)),
                    (9, typeof(Hailstorm)),
                    (9, typeof(Thunder)),
                },
            },
            // 三层故障机器人的**第二套设计「事件机」**（Key `DEFECT_EVENT`，用户 2026-11-03；
            // 第一套是「能力机」`DefectScript`）。
            // 特殊效果「**一心化万**」：万物一心只返 0 费**攻击**牌，且每返一张 ⇒ **所有单位** +1 力量。
            // 剧本见 Core/EventMachineScript.cs，落点见 Core/EventMachineMechanics.cs 与
            // Patches/BossAllForOneFilterPatch.cs；设计记录见 docs/plans/boss-snake-eyes-and-event-machine.md。
            new BossVariant
            {
                Key = "DEFECT_EVENT",
                Enabled = Core.BossLineups.EventMachineActive,
                Deck = Core.EventMachineScript.Deck(),
                Relics = Core.EventMachineScript.Relics(),
                Script = Core.EventMachineScript.Build(),
                // ★ 2026-12-04：打出「超能光束」时说一句（十六进制 + 抖动，故意有 2 处损坏）。
                //   事件机的超能光束是剧本里 Free<Hyperbeam>() 打的，一样走 PlayOne。
                CardPlayLines = new Dictionary<string, (string, string)>(StringComparer.Ordinal)
                {
                    ["HYPERBEAM"] = ("monsters", "DEFECT_BOSS.line.overload"),
                },
                SpecialLoc = "DEFECT_BOSS.one_for_all",        // 特殊效果「一心化万」
                SpecialPower = typeof(Powers.BossAllForOnePower),
        // 2026-11-13 (dread): 同名「一心化万」，第 4、9 回合多打一张疯狂进食+'
        SpecialLocDread = "DEFECT_BOSS.one_for_all_dread",
                // 进阶（用户 2026-11-04）：8 = 升级所有防御；9 = 升级疯狂进食。
                // （升级按类型 ⇒ 剧本里的防御全部变「防御+」。）
                AscensionUpgrades = new List<(int, Type)>
                {
                    (8, typeof(DefendDefect)),
                    (9, typeof(FeedingFrenzy)),
                },
                // 用户 2026-11-03：「因为大蘑菇，额外给他添加 20 最大生命值」——
                // 大蘑菇的 +20 是「拾起时」钩子给的，影子玩家收不到 ⇒ 写进变体的 HpBonus。
                HpBonus = 20,
            },
        },
        // ★ v0.2.419：三层故障机器人有**两套非主设计**（事件机 / 状态机）。
        //   `VariantsByAct` 一幕只放得下一套（事件机），第二套（状态机）必须挂在 ExtraVariants，
        //   否则 `ActiveVariant` 永远读不到它 —— 那正是「fight DEFECT_EVENT_BOSS_ENCOUNTER 打成能力机」的真根因。
        //   判定顺序：先 VariantsByAct 那一套，再按本表顺序；取第一个 Enabled() 为真的。
        ExtraVariants = new Dictionary<int, List<BossVariant>>
        {
            [2] = new List<BossVariant>
            {
                // ★ 三层故障机器人的**第三套设计「状态机」**（Key `DEFECT_STATUS`，用户 2026-11-05）。
                //   原本是二层的「同步机」，用户 2026-11-05 决定挪到三层当第 3 个故障 Boss
                //   （"它的伤害已经比所有三层 Boss 都高了，削弱到二层强度只能重做，但我挺喜欢这个设计"），
                //   顺带吃到三层血量，并削弱特殊效果（首次抽到状态牌不再给她力量）。
                //   特殊效果「同步」见 Powers/BossSyncPower.cs，剧本见 Core/StatusDefectScript.cs。
                new BossVariant
                {
                    Key = "DEFECT_STATUS",
                    Enabled = Core.BossLineups.StatusActive,
                    Deck = Core.StatusDefectScript.Deck(),
                    Relics = Core.StatusDefectScript.Relics(),
                    Script = Core.StatusDefectScript.Build(),
                    // ★ 2026-12-04（用户）：状态机打出「散射炮」时说「Burn Out」的十六进制编码。
                    //   那句英文取自 1 代崩坠「铜质机械人偶」的金卡 AUTOMATON-BURN_OUT（效果与散射炮相近）。
                    CardPlayLines = new Dictionary<string, (string, string)>(StringComparer.Ordinal)
                    {
                        ["FLAK_CANNON"] = ("monsters", "DEFECT_BOSS.line.burn_out"),
                    },
                    SpecialLoc = "DEFECT_BOSS.status",
        // ★ 恐惧模式：同名「状态机」；用户给的恐惧版正文与现有实现一致 ⇒ 只备一份同文案
        SpecialLocDread = "DEFECT_BOSS.status_dread",
                    SpecialPower = typeof(Powers.BossSyncPower),
                    // 用户 2026-11-05：进阶 8 = 升级「强撑」「高速脱离」；进阶 9 = 升级「污秽攻击」+ 获得「数据磁盘」
                    AscensionUpgrades = new List<(int, Type)>
                    {
                        (8, typeof(MegaCrit.Sts2.Core.Models.Cards.FightThrough)),
                        (8, typeof(MegaCrit.Sts2.Core.Models.Cards.BoostAway)),
                        (9, typeof(MegaCrit.Sts2.Core.Models.Cards.GunkUp)),
                    },
                    AscensionRelics = new List<(int, Type)>
                    {
                        (9, typeof(MegaCrit.Sts2.Core.Models.Relics.DataDisk)),
                    },
                },
            },
        },
        // ★待设计：第 1 幕冰球 / 第 2 幕雷球
    };

    public static readonly BossDefinition Necrobinder = new()
    {
        Key = "NECROBINDER_BOSS",
        VisualScene = "necrobinder",
        CharacterType = typeof(MegaCrit.Sts2.Core.Models.Characters.Necrobinder),
        // 基础血量 66；第一幕 = 66 + 120 = 186
        // ⚠ 第三幕「根除骨」= 66 + 480 + **31（布质果实）** = 577。那 31 点靠遗物的「拾起时」钩子
        //    对影子玩家不触发（实测只有 516），所以直接写进第三幕的定义值，别再让遗物重复加。
        Hp = new[] { 66, 66, 97, 66 },
        Energy = new[] { 3, 3, 4, 4 },
        HandSize = new[] { 5, 5, 6, 6 },
        // 第二幕「灵魂骨」的「拖延+」：**下回合 +2 能量要真的到账**
        // （3 基础 + 2 = 5，够第 2 回合的「守墓人+ 死者苏生+死亡行军」——0.115 起死亡行军 0 费，
        //  那一套只要 4 点，多的 1 点不用；见 `SoulBoneScript` 里逐回合的对账；
        //  其余两幕的剧本自己把能量写死，维持「只删不发」的老行为）
        HonorsNextTurnEnergyActs = new[] { 2 },
        // 第一幕：灾厄骨（NecrobinderScript）
        // 第二幕：**灵魂骨**（SoulBoneScript，「灵魂绑定」= 玩家抽牌也算她抽牌）
        // 第三幕：根除骨（NecrobinderAct3Script）
        DeckByAct = new List<Type>?[]
        {
            NecrobinderScript.Deck(), SoulBoneScript.Deck(), NecrobinderAct3Script.Deck(), null,
        },
        RelicsByAct = new List<Type>?[]
        {
            NecrobinderScript.Relics(), SoulBoneScript.Relics(), NecrobinderAct3Script.Relics(), null,
        },
        ScriptByAct = new BossScript?[]
        {
            NecrobinderScript.Build(), SoulBoneScript.Build(), NecrobinderAct3Script.Build(), null,
        },
        // 特殊效果按幕：第一幕「时候未到」；第二幕「灵魂绑定」；第三幕「预借时间」
        SpecialLocByAct = new string?[]
        {
            "NECROBINDER_BOSS.special", "NECROBINDER_BOSS.soul_bound",
            "NECROBINDER_BOSS.borrowed_time", null,
        },
        SpecialPowerByAct = new Type?[]
        {
            typeof(Powers.NotYetPower), typeof(Powers.BossSoulBoundPower),
            typeof(Powers.BorrowedTimeBossPower), null,
        },
        // ★ 2026-11-13（恐惧模式）：按幕的恐惧版特殊效果。
        //   目前只有第三幕「根除骨·预借时间」有（门槛 10 → **6** 点能量；
        //   「玩家本回合所有牌 +1 费 + 她 +1 能量」那一半正常模式就已经是现状）。
        //   第一 / 二幕留空 ⇒ `SpecialLocForAct` 自动退回正常模式那一份。
        SpecialLocDreadByAct = new string?[]
        {
            // 第一幕「灾厄骨」：恐惧版**去掉**「回合结束用格挡/召唤物紧急续命」那条保护
            "NECROBINDER_BOSS.special_dread", "NECROBINDER_BOSS.soul_bound_dread", "NECROBINDER_BOSS.borrowed_time_dread", null,
        },
        // 进阶加成（用户设计，2026-10-24 用户要求：**原来"所有幕都吃"的四条只对第一幕生效**）：
        //   · 第一幕灾厄骨：进阶 8 厄运之衣+；进阶 9 友谊+、无处可逃+、荒疫打击+
        //   · 进阶 8（第二幕）：升级「死亡之舞」「违逆」；进阶 9（第二幕）：升级「切断」「灵魂风暴」
        //     ★ v0.2.1014（用户 2026-11-30：「削弱灵魂骨，进阶 9 改为升级切断和灵魂风暴」）：
        //       原来进阶 9 升的是「死亡行军」+「切断」，死亡行军那半改成**灵魂风暴**。
        //   · 进阶 8（第三幕）：升级「死亡之舞」（根除骨自己也带这张）
        //   · 进阶 9（第三幕）：升级「友谊」「钙化」
        AscensionUpgradesByAct = new List<(int, int, Type)>
        {
            (8, 1, typeof(Shroud)),
            (9, 1, typeof(Friendship)),
            (9, 1, typeof(NoEscape)),
            (9, 1, typeof(BlightStrike)),
            (8, 2, typeof(DanseMacabre)),
            (8, 2, typeof(Defy)),
            (9, 2, typeof(Severance)),
            (9, 2, typeof(SoulStorm)),
            (8, 3, typeof(DanseMacabre)),
            (9, 3, typeof(Friendship)),
            (9, 3, typeof(Calcify)),
        },
        // ⚠ 这里**故意留空**：用户 2026-10-24 要求把「厄运之衣 / 友谊 / 无处可逃 / 荒疫打击」
        //   从「所有幕」收窄成「只有第一幕」，所以它们全部搬到上面的 AscensionUpgradesByAct(…, 1, …)。
        //   注意连带影响：`CharBossMonster.EffectiveDrainOrder` 里「进阶 9 跳过无处可逃那一对」的判定
        //   也改成只看第一幕 —— 否则第二幕（灵魂骨）会用第一幕的表却少升一对。
        AscensionUpgrades = new List<(int, Type)>
        {
        },
        // 进阶遗物（**按幕**）：
        //   · 第一幕灾厄骨：进阶 8 的「不死符文」（以前写在全局 AscensionRelics 里，
        //     结果第三幕的根除骨也吃到了一件 —— 那不是同一个 Boss，用户实测）
        //   · 第三幕根除骨：进阶 8 的「骇人头盔」
        AscensionRelicsByAct = new List<(int, int, Type, Type?)>
        {
            (8, 1, typeof(UndyingSigil), null),
            (8, 3, typeof(IntimidatingHelmet), null),
        },
        // 三层亡灵契约师的**第二套设计「养手骨」**（Key `NECROBINDER_OSTY`，用户 2026-11-03；
        // 第一套是「根除骨」）。奥斯提轴：召唤 → 奥斯提攻击牌。
        // 特殊效果「不死」（`Powers/BossOstyUndyingPower`）：奥斯提不会死；它替她挡未格挡的攻击伤害
        // 直到只剩 1 点生命，之后由她替它承担（与「为你而死」兼容、不递归）。
        VariantsByAct = new BossVariant?[]
        {
            // ⚠ 这里以前**误粘了一份「一层铁甲战士第二套设计 打击战 IRONCLAD_STRIKE」**。
            //   危害（玩家 2026-11-08 实测截图：「boss 杂交了，意图是打击战但人和初始遗物是亡灵契约师」）：
            //   `StrikeActive()` 只看「本场遭遇/阵容里有没有 IRONCLAD_STRIKE」，**不看是谁的变体**
            //   ⇒ 一层阵容里排到打击战时，**亡灵契约师这一档也命中** ⇒ 灾厄骨拿了打击战的
            //   卡组 / 遗物（燃烧之血、护喉甲）/ 特殊效果（痛击）/ 剧本。
            //   第一幕 = **血肉骨**（下面这块，用户 2026-11-10；剧本 <c>Core/FleshBoneScript.cs</c>）；
            //   第二幕 = 虚无骨（用户 2026-11-09）；第三幕 = 养手骨。
            new BossVariant
            {
                Key = "NECROBINDER_FLESH",
                Enabled = Core.BossLineups.FleshActive,
                Deck = Core.FleshBoneScript.Deck(),
                Relics = Core.FleshBoneScript.Relics(),
                Script = Core.FleshBoneScript.Build(),
                SpecialLoc = "NECROBINDER_BOSS.devour_life",   // 特殊效果「吞噬生命」
                // 2026-11-13（恐惧模式）：同名「吞噬生命」+ 每次 6 格挡（正常 4）+ 血肉戏法按升级版算
                SpecialLocDread = "NECROBINDER_BOSS.devour_life_dread",
                SpecialPower = typeof(Powers.BossDevourLifePower),
                // 进阶（用户 2026-11-10 第三轮改稿）：8 = 升级护卫、吸引仇恨；
                //                                  9 = **只升级摧残**。
                //   ⚠ 剧本里 2/9 回合的恐惧本来就写明是「恐惧+」（卡面升级，与进阶无关）；
                //     5/7 回合的吸引仇恨写的是不升级版，A8 那一条会按**卡类型**把它升上去。
                AscensionUpgrades = new List<(int, Type)>
                {
                    (8, typeof(Bodyguard)),
                    (8, typeof(PullAggro)),
                    (9, typeof(Debilitate)),
                },
                // ★ v0.2.798（用户 2026-11-19：「恐惧模式下血肉骨的血肉戏法没有升级」）：
                //   血肉骨是第一幕（act 0），恐惧模式要**升级「血肉戏法」**（9 → 13，`OnUpgrade` +4）。
                //   以前只有 `FleshBone.SleightNow` 在**意图/伤害计算**里 +4，而牌本身没升级 ⇒
                //   她身上那层 `SleightOfFleshPower` 还是按牌面 9 点结算（用户看到的就是「没升级」）。
                //   走 `DreadUpgradesByAct` 通道（卡组与剧本手牌里同名那张都会升级）。
                DreadUpgrades = new List<Type> { typeof(SleightOfFlesh) },   // 恐惧模式：血肉戏法升到 13
            },
            new BossVariant
            {
                Key = "NECROBINDER_ETHEREAL",
                Enabled = Core.BossLineups.EtherealActive,
                Deck = Core.EtherealBoneScript.Deck(),
                Relics = Core.EtherealBoneScript.Relics(),
                Script = Core.EtherealBoneScript.Build(),
                SpecialLoc = "NECROBINDER_BOSS.void_call",       // 特殊效果「虚空之唤」
                // 2026-11-13（恐惧模式）：同名「虚空之唤」+ 战斗开始就直接生效（不必等她打女妖之嚎）
                SpecialLocDread = "NECROBINDER_BOSS.void_call_dread",
                SpecialPower = typeof(Powers.BossVoidCallPower),
                // 进阶（用户 2026-11-09）：8 = 升级灰烬之灵、违逆；9 = 升级友谊。
                AscensionUpgrades = new List<(int, Type)>
                {
                    (8, typeof(SpiritOfAsh)),
                    (8, typeof(Defy)),
                    (9, typeof(Friendship)),
                },
            },
            new BossVariant
            {
                Key = "NECROBINDER_OSTY",
                Enabled = Core.BossLineups.OstyActive,
                Deck = Core.OstyKeeperScript.Deck(),
                Relics = Core.OstyKeeperScript.Relics(),
                Script = Core.OstyKeeperScript.Build(),
                SpecialLoc = "NECROBINDER_BOSS.undying",       // 特殊效果「不死」
                SpecialPower = typeof(Powers.BossOstyUndyingPower),
                // 进阶（用户 2026-11-03）：8 = 升级死亡之舞、来生 + 获得遗物「骇人头盔」；
                //                          9 = 升级致死性。
                // ★ v0.2.367（用户 2026-11-04）：「削弱，把钙化换成来生」⇒ 钙化已从她的卡组/剧本里移除，
                //   第 5 回合现在是**两张来生**；进阶 8 的来生升级按**类型**生效 ⇒ 两张一起升。
                AscensionUpgrades = new List<(int, Type)>
                {
                    (8, typeof(DanseMacabre)),
                    (8, typeof(Afterlife)),
                    (9, typeof(Lethality)),
                },
                AscensionRelics = new List<(int, Type)>
                {
                    (8, typeof(IntimidatingHelmet)),
                },
                // ★ 2026-11-26（用户：「养手骨的恐惧增强好像没有写（第五回合的第一张来生更换为钙化+）」）：
                //   换牌本身在 `OstyKeeperScript.DreadTurn5Override` 里（第 5 回合第一张「来生」→「钙化」）；
                //   这里补上 `DreadUpgrades`，让 wiki 的「恐惧升级」那一行显示出来
                //   （同名卡按类型升级 ⇒ 显示为「钙化」）。
                DreadUpgrades = new List<Type> { typeof(Calcify) },
            },
            null,
        },
    };

    public static readonly BossDefinition Regent = new()
    {
        Key = "REGENT_BOSS",
        VisualScene = "regent",
        CharacterType = typeof(MegaCrit.Sts2.Core.Models.Characters.Regent),
        // 基础血量 = 角色起始血量 75（不按幕递增）
        Hp = new[] { 75, 75, 75, 75 },
        // 能量：**基础 3**（用户订正）。涅奥的祝福 −1 ⇒ 实际 2；有加费遗物才到 3
        //（第三幕无色储君带了天鹅绒颈圈 +1 ⇒ 3）。第二幕的逐回合能量由剧本自己写死。
        Energy = new[] { 3, 3, 3, 3 },
        HandSize = new[] { 6, 5, 6, 6 },
        // 第一幕：碎屑储君（生成碎屑 + 彗星特殊效果，剧本见 Core/DebrisRegentScript.cs）
        // 第二幕：铸剑储君（铸造/君王之剑，剧本见 Core/RegentScript.cs；能量由剧本逐回合写死）
        // 第三幕：无色储君（生成牌轴 + 共鸣，剧本见 RegentScript.BuildAct3）
        DeckByAct = new List<Type>?[]
        {
            DebrisRegentScript.Deck(), RegentScript.Deck(), RegentScript.DeckAct3(), null,
        },
        RelicsByAct = new List<Type>?[]
        {
            DebrisRegentScript.Relics(), RegentScript.Relics(), RegentScript.RelicsAct3(), null,
        },
        ScriptByAct = new BossScript?[]
        {
            DebrisRegentScript.Build(), RegentScript.Build(), RegentScript.BuildAct3(), null,
        },
        // 特殊效果按幕区分：
        //   · 第一幕「碎屑储君」= 彗星（生成碎屑改判给玩家、打出碎屑清负面）
        //   · 第二幕「铸剑储君」= 何人僭越
        //   · 第三幕「无色储君」= 共鸣（玩家生成卡牌时也触发储君的创世之柱）
        SpecialLocByAct = new string?[]
        {
            "REGENT_BOSS.comet", "REGENT_BOSS.special", "REGENT_BOSS.resonance", null,
        },
        // ★ 2026-11-13（恐惧模式）：按幕的恐惧版特殊效果。
        //   · 第一幕「碎屑储·彗星」：**改由用户 2026-11-19 定稿** —— 恐惧版只保留
        //     「打出碎屑时清除所有玩家的虚弱/易伤」（不再给 10 点格挡、也不再让敌方各失去 10 点生命），
        //     见 `CometBossPower.AfterCardPlayed` 里的 `dread` 分支。
        //   · 第二幕「铸剑储·何人僭越」：不再扣她的铸造，且每回合可多次触发
        //   · 第三幕「无色储·共鸣」：留空（还没做）⇒ 自动退回正常模式那一份
        SpecialLocDreadByAct = new string?[]
        {
            "REGENT_BOSS.comet_dread", "REGENT_BOSS.special_dread", "REGENT_BOSS.resonance_dread", null,
        },
        SpecialPowerByAct = new Type?[]
        {
            typeof(Powers.CometBossPower), typeof(Powers.KnowThyPlacePower), typeof(Powers.ResonancePower), null,
        },
        // 进阶加成（用户设计）：
        //   · 第一幕：进阶 8 获得遗物「星系尘埃」+ 群星之子升级；进阶 9 第一张碰撞轨迹、太阳打击升级
        //     （按张升级写在剧本里：ScriptCard.UpgradeMinAscension）
        //     ★ 2026-11-26（用户：「进阶8 的群星之子升级不应该只写在剧本里，而应该和其他的一样，
        //       写在进阶升级那里」）⇒ 群星之子挪进下面的 `AscensionUpgradesByAct`（(8, 1, ChildOfTheStars)），
        //       剧本里那张不再带 `UpgradeMinAscension`。
        //   · 第二幕：进阶 8 招架+、所向无敌+；进阶 9 熔炉+
        //   · 第三幕：进阶 8 = 升级第 1 回合那张「创世之柱」（写在剧本里：`UpgradeMinAscension = 8`）
        //     + 获得遗物「君王矿石」；进阶 9 炸弹+
        AscensionUpgradesByAct = new List<(int, int, Type)>
        {
            (8, 1, typeof(ChildOfTheStars)),   // 第一幕：群星之子（2026-11-26 从剧本挪到这里）
            (8, 2, typeof(Parry)),
            (8, 2, typeof(IAmInvincible)),
            (9, 2, typeof(Furnace)),
            (9, 3, typeof(TheBomb)),
        },
        AscensionRelicsByAct = new List<(int, int, Type, Type?)>
        {
            (8, 1, typeof(MegaCrit.Sts2.Core.Models.Relics.GalacticDust), null),   // 星系尘埃
            (8, 3, typeof(Regalite), null),                                       // 君王矿石（2026-10-24 从常备改成进阶奖励）
        },
        // 进阶 8 的奖励遗物「奥利哈钢」要看「回合结束时有没有格挡」，而影子玩家的遗物收不到
        // 原版派发 ⇒ 必须由 BossRelicHookBridge 手动补跑。储君这一族本来没有任何「战斗内触发」
        // 的遗物（天赋君权在进房间、护喉甲在战斗开始、红面具由 BossHookBridge 管），
        // 所以对另外三幕是空操作。
        FireBossRelicHooks = true,
        // 二层「征服者储君」：抉择，抉择（抽 3）与光子切割+（抽 1）本来会往手牌里塞牌，
        // 而她的手牌恒等于剧本 ⇒ 抽牌照常发生、抽进来的牌当场挪回抽牌堆顶
        // （用户 2026-11-02：「拦掉抉择抉择和光子切割+的抽牌」）。
        // ⚠ 不用 BlocksVanillaDraw：那是**整只 Boss 级**的开关，会连带影响另外三幕。
        KeepsScriptedHandByAct = new[] { false, true, false, false },
        // 二层储君的**第二套设计「王储」**（Key `REGENT_KING`，用户 2026-11-02；第一套是铸剑储君）；
        // 三层储君的**第二套设计「辉星储」**（用户 2026-10-28；第一套是无色储君）。
        // 与「刀猎/炼药猎」「易伤战/巨石战」同一套机制：以**房间遭遇**为准，拿不到遭遇才按种子 50/50。
        VariantsByAct = new BossVariant?[]
        {
            // ★ 一层储君的**第二套设计「轰击储」**（用户 2026-11-04）。特殊效果「**环绕轨道**」：
            //   你以 1 层「光谱偏移」开局；她第一回合被击晕，第二回合打出「轰击」之后
            //   就被击晕到「你打出过无色牌的第五个回合」为止（轰击在她消耗牌堆里每回合自动复燃）；
            //   唤醒之后轰击反过来打她自己，进入两回合循环。设计原文见 docs/plans/boss-regent-bombard.md。
            //   与「铸剑/王储」「无色/辉星」同一套机制：以**房间遭遇**为准，拿不到遭遇才按种子 50/50
            //   （第一套是「碎屑储君」`DebrisRegentScript`）。
            new BossVariant
            {
                Key = "REGENT_BOMBARD",
                Enabled = Core.BossLineups.BombardActive,
                Deck = Core.RegentBombardScript.Deck(),
                Relics = Core.RegentBombardScript.Relics(),
                // ★ v0.2.939：运行期求值 —— 恐惧模式要多带一件「灯笼」（见 RegentBombardScript.Relics）
                RelicsFactory = Core.RegentBombardScript.Relics,
                Script = Core.RegentBombardScript.Build(),
                SpecialLoc = "REGENT_BOSS.orbital",           // 特殊效果「环绕轨道」
                // 2026-11-13（恐惧模式）：同名「环绕轨道」+ **第 1 回合**就打轰击（正常是第 2 回合）
                SpecialLocDread = "REGENT_BOSS.orbital_dread",
                SpecialPower = typeof(Powers.BossOrbitalBombardPower),
                // ★ v0.2.1156（用户 2026-12-09）：「增强轰击储，他全难度获得药水腰带（使他有 2 个药水栏位），
                //   战斗开始时带有 2 瓶马萨雷斯的赠礼」。
                //   栏位数在这里写死 2（影子玩家的遗物钩子不跑 ⇒ 不能只靠药水腰带的 `AfterObtained`）；
                //   开场药水由 `CharBossMonster.EnsurePotionsOnce` 按这两个字段发放。
                //   第 2 回合（恐惧：第 1 回合）喝掉这两瓶 —— 见 `RegentBombardScript.turnBombard.Potions`。
                Potions = Core.RegentBombardScript.InitialPotions(),
                PotionSlots = 2,
                HealPerPotion = 0,          // 喝药不回血（和炼药猎「调制」区分开）
                // 进阶（用户 2026-11-04）：8 = 升级群星斗篷、拳斗；9 = 升级星灭 + 获得遗物「金刚杵」。
                AscensionUpgrades = new List<(int MinAscension, Type Card)>
                {
                    (8, typeof(CloakOfStars)),
                    (8, typeof(Fisticuffs)),
                    (9, typeof(DyingStar)),
                },
                AscensionRelics = new List<(int MinAscension, Type Relic)>
                {
                    (9, typeof(MegaCrit.Sts2.Core.Models.Relics.Vajra)),
                },
            },
            // 二层储君的**第二套设计「王储」**（Key `REGENT_KING`）。特殊效果「**征服者**」：
            // 她每**把一张牌放回抽牌堆顶部**（光子切割 / 宇宙冷漠），所有玩家各得 1 层「麻痹」
            // （`Powers/ParalysisPower`：下一张攻击牌伤害 -50%，每多 1 层再 -50%、2 层即 -100%，
            // 打出下一张攻击牌后失效）。剧本见 Core/KingRegentScript.cs，
            // 设计记录见 docs/plans/boss-king-regent.md。
            new BossVariant
            {
                Key = "REGENT_KING",
                Enabled = Core.BossLineups.KingActive,
                Deck = Core.KingRegentScript.Deck(),
                Relics = Core.KingRegentScript.Relics(),
                Script = Core.KingRegentScript.Build(),
                SpecialLoc = "REGENT_BOSS.conqueror",          // 特殊效果「征服者」
                // 2026-11-13（恐惧模式）：同名「征服者」+ 额外「本回合 −1 力量（王之凝视）」
                SpecialLocDread = "REGENT_BOSS.conqueror_dread",
                // 恐惧模式还要**升级「王者之拳」**（走 DreadUpgrades 通道，运行期才判）
                DreadUpgrades = new List<Type> { typeof(MonarchsGaze) },
                SpecialPower = typeof(Powers.BossConquerorPower),
                // 进阶（用户 2026-11-02）：8 = 升级宇宙冷漠 + 获得遗物「奥利哈钢」；
                //   · v0.2.324 削弱：不再升级王者之拳（进阶 9 的名单里原本只有它，
                //     用户原话写的是「王者之踢」，但王者之踢从来不在这张表里）。
                //   · v0.2.325（用户 2026-11-02）：「战火铸就改征召上前，进阶 9 改成升级征召上前
                //     并添加抱抱先生」⇒ 进阶 9 = 升级**征召上前** + 获得遗物**抱抱先生**
                //     （`MrStruggles`：她回合开始对所有玩家造成「她的回合数」点无来源伤害）。
                AscensionUpgrades = new List<(int, Type)>
                {
                    (8, typeof(CosmicIndifference)),
                    (9, typeof(SummonForth)),
                },
                AscensionRelics = new List<(int, Type)>
                {
                    (8, typeof(Orichalcum)),   // 奥利哈钢：回合结束没有格挡 → +6 格挡
                    // 抱抱先生：回合开始对所有玩家造成「她的回合数」点 Unpowered 伤害
                    //（原版钩子对影子玩家不触发 ⇒ 由 Core/MrStrugglesPlays 在她的回合开始手动结算）
                    (9, typeof(MegaCrit.Sts2.Core.Models.Relics.MrStruggles)),
                },
            },
            new BossVariant
            {
                Key = "REGENT_STAR",
                Enabled = Core.BossLineups.StarRegentActive,
                Deck = Core.RegentStarScript.Deck(),
                Relics = Core.RegentStarScript.Relics(),
                Script = Core.RegentStarScript.Build(),
                SpecialLoc = "REGENT_BOSS.stellar",            // 特殊效果「群星荟萃」
                // 2026-11-13（恐惧模式）：同名「群星荟萃」+ 第3/4回合换牌让七星打得出去
                SpecialLocDread = "REGENT_BOSS.stellar_dread",
                SpecialPower = typeof(Powers.BossStellarGatheringPower),
                // ★★ v0.2.1753（用户 2026-12-30：「拦掉辉星储原版的抽牌」）：
                //   她的「汇流 / 群星斗篷」会给 `DRAW_CARDS_NEXT_TURN_POWER`（下回合抽牌），
                //   而她的**手牌是剧本每回合重造的**（`BossScriptRunner.BuildHand`）⇒ 原版真的抽进来
                //   一张，手牌就多一张、意图也跟着对不上（和物理机的「超越光速」同一个坑）。
                //   斗蛐蛐里没有真人玩家、那张原版抽牌照抽 ⇒ 必须把这条拦掉
                //   （`ShadowBossNoDrawPatch` 认的就是这个开关；印牌那条另有补丁）。
                BlocksVanillaDraw = true,
                // 进阶（用户 2026-10-28）：8 = 获得遗物「星际尘埃」；9 = 升级「剑雨」+「王者之拳」。
                AscensionUpgrades = new List<(int MinAscension, Type Card)>
                {
                    // 2026-11-07 用户：「辉星储进阶8应该添加遗物星系尘埃并升级卡牌群星斗篷」。
                    (8, typeof(CloakOfStars)),
                    (9, typeof(Salvo)),
                    (9, typeof(KinglyPunch)),
                },
                AscensionRelics = new List<(int MinAscension, Type Relic)>
                {
                    // 2026-11-07：进阶 8 = 星系尘埃（GalacticDust）；进阶 9 的「赤牛」按用户要求删除。
                    (8, typeof(MegaCrit.Sts2.Core.Models.Relics.GalacticDust)),
                },
            },
            null,
        },
        // ★ v0.2.420（用户 2026-11-05）：二层储君现在有**两套非主设计**（王储 / 仆从储）。
        //   `VariantsByAct` 一幕只放得下一套（王储），第二套（仆从储）挂 ExtraVariants[1]。
        ExtraVariants = new Dictionary<int, List<BossVariant>>
        {
            [1] = new List<BossVariant>
            {
                // 二层储君的**第三套设计「仆从储」**（Key `REGENT_MINION`）：
                //   特殊效果「征召上前」= 打出仆从牌时不足 2 只就改为召唤 + 自己用牌涨力量时友方同涨。
                //   三只仆从怪物见 Monsters/MinionMonsters.cs；剧本见 Core/RegentMinionScript.cs。
                new BossVariant
                {
                    Key = "REGENT_MINION",
                    Enabled = Core.BossLineups.MinionActive,
                    Deck = Core.RegentMinionScript.Deck(),
                    Relics = Core.RegentMinionScript.Relics(),
                    Script = Core.RegentMinionScript.Build(),
                    SpecialLoc = "REGENT_BOSS.minion",
                // 2026-11-13（恐惧模式）：同名「征召上前」+ 仆从数不足 **1** + 俯冲仆从伤害仍是 16
                SpecialLocDread = "REGENT_BOSS.minion_dread",
                    SpecialPower = typeof(Powers.BossCallToArmsPower),
                    // 用户 2026-11-05：进阶 8 = 升级护驾！！！、群星之子；
                    //                 进阶 9 = 升级下去！、冲锋！！、类星体（连带它印出来的震荡波 / 究极打击）。
                    AscensionUpgrades = new List<(int, Type)>
                    {
                        (8, typeof(Guards)),
                        (8, typeof(ChildOfTheStars)),
                        (9, typeof(Begone)),
                        (9, typeof(Charge)),
                        (9, typeof(Quasar)),
                        (9, typeof(Shockwave)),
                        (9, typeof(MegaCrit.Sts2.Core.Models.Cards.UltimateDefend)),
                        // ★ 2026-11-05（用户）：进阶 9 同样升级「仆从俯冲」「仆从打击」；进阶 8 升级「仆从捐躯」。
                        (9, typeof(MegaCrit.Sts2.Core.Models.Cards.MinionDiveBomb)),
                        (9, typeof(MegaCrit.Sts2.Core.Models.Cards.MinionStrike)),
                        (8, typeof(MegaCrit.Sts2.Core.Models.Cards.MinionSacrifice)),
                    },
                },
            },
            // ★ 2026-11-10（用户）三层储君的**第三套设计「抉择储」**（Key `REGENT_CHOICE`）。
            //   特殊效果「指导」：她打「抉择，抉择」时由**玩家**替他挑那张要被重复打出 3 次的牌
            //   （知识恶魔那套选牌界面；多人时由被他锁定的那位选，选完他才继续打后面的牌）。
            //   剧本 Core/ChoiceRegentScript.cs（13 回合、9～13 循环），
            //   选择接管见 Patches/ChoiceRegentPickPatch.cs + Core/ChoiceRegent.cs。
            [2] = new List<BossVariant>
            {
                new BossVariant
                {
                    Key = "REGENT_CHOICE",
                    Enabled = Core.BossLineups.ChoiceActive,
                    Deck = Core.ChoiceRegentScript.Deck(),
                    Relics = Core.ChoiceRegentScript.Relics(),
                    Script = Core.ChoiceRegentScript.Build(),
                    SpecialLoc = "REGENT_BOSS.guide",
                    // 2026-11-13（恐惧模式）：同名「指导」+「由玩家替他挑 2 张（再打一次抉择，抉择、拦掉抽牌）」
                    SpecialLocDread = "REGENT_BOSS.guide_dread",
                    SpecialPower = typeof(Powers.BossGuidePower),
                    // ★ 2026-11-10（用户）：「拦掉原版的抽牌，但不拦燃烧木棍的印牌」。
                    //   必须拦：她的「抉择，抉择+」自己会 `CardPileCmd.Draw(5)`，而她的手牌恒等于剧本
                    //   ⇒ 真抽 5 张进来，那次「挑一张技能牌」的候选就变成 10 张（用户要的是**5 张**）。
                    //   燃烧木棍走的是它自己的「消耗 → 印牌」钩子，不是抽牌 ⇒ 不受这条影响。
                    BlocksVanillaDraw = true,
                    // 进阶（用户 2026-11-10）：8 = 升级群星之子、收集光辉；9 = 升级淬炼刀刃、震荡波。
                    // （用户第二轮订正：「进阶9不再升级共鸣」⇒ 共鸣已从这张表里移除。）
                    // 「崇拜」全难度都是升级版 ⇒ 写在剧本里（`Upgraded = true`），不进这张表。
                    AscensionUpgrades = new List<(int MinAscension, Type Card)>
                    {
                        (8, typeof(ChildOfTheStars)),
                        (8, typeof(GatherLight)),
                        (9, typeof(RefineBlade)),
                        (9, typeof(Shockwave)),
                    },
                },
            },
        },
    };

#if STS2_113
    // ⚠ 0.113.0 才有「愚者（Fool）」这个角色与整套塔罗牌 ⇒ 这一个 Boss 只在 111 构建里存在。
    /// <summary>
    /// 三层 1 号「**塔罗愚**」（用户 2026-11-14；完整口径见 docs/plans/boss-fool-tarot.md）。
    ///   · 特殊效果「愚者」= <see cref="Powers.BossFoolPower"/>：被施加灾厄时先用格挡抵消等量灾厄；
    ///   · 卡组只有 3 张神话形态（其余全是印出来的塔罗牌）⇒ 拦掉原版抽牌/印牌/捞牌；
    ///   · 恐惧模式：**非无色牌全部升级**（走 DreadUpgradesByAct 这条运行期通道）。
    /// </summary>
    public static readonly BossDefinition Fool = new()
    {
#if STS2_113
        Key = "FOOL_BOSS",
#endif
        VisualScene = "fool",
        CharacterType = PlaceholderCharacterType,
        // 愚者基础血量 77；涅奥的祝福再按幕加（拾起 +120 / 每进一幕 +180）
        Hp = new[] { 77, 77, 77, 77 },
        // ⚠ 能量**就是愚者本人的 3 点**，不要为了「剧本里的牌全打得出去」把它调大：
        //   他多出来的能量来自塔罗牌自己 —— 皇帝 = 获得 7 点能量、星星 = 下回合 3 点、太阳 = 2 点。
        //   用户 2026-11-14 口径（第一回合写「神话形态、神话形态（没费）、神话形态（没费）」）
        //   就是按「3 费只够打 1 张神话形态」设计的。
        Energy = new[] { 3, 3, 3, 3 },
        HandSize = new[] { 5, 5, 6, 6 },
        DeckByAct = new List<Type>?[] { null, null, TarotFoolScript.Deck(), null },
        RelicsByAct = new List<Type>?[] { null, null, TarotFoolScript.Relics(), null },
        ScriptByAct = new BossScript?[] { null, null, TarotFoolScript.Build(), null },
        // ★ 2026-12-04（用户）：愚者**只会叫** —— 打出不同塔罗牌对应不同叫声（三选一，按牌分）。
        //   依据是官方给他的台词本来就全是拟声词（叽 / 啾 / 哇；英文写作 Ki / Cho / Wah）。
        //   ⚠ 「死亡」这张牌的中文卡名是「**死神**」，entry = DEATH。
        //   一回合最多一句（SayLine 的总闸门），所以同一回合连打几张也只叫一声。
        CardPlayLines = new Dictionary<string, (string, string)>(StringComparer.Ordinal)
        {
            // 哇！ —— 正义 / 月亮 / 战车 / 死亡 / 塔
            ["JUSTICE"] = ("monsters", "FOOL_BOSS.line.wah"),
            ["THE_MOON"] = ("monsters", "FOOL_BOSS.line.wah"),
            ["THE_CHARIOT"] = ("monsters", "FOOL_BOSS.line.wah"),
            ["DEATH"] = ("monsters", "FOOL_BOSS.line.wah"),
            ["THE_TOWER"] = ("monsters", "FOOL_BOSS.line.wah"),
            // 啾！ —— 节制
            ["TEMPERANCE"] = ("monsters", "FOOL_BOSS.line.cho"),
            // 叽！ —— 神话形态 / 魔术师 / 审判 / 恋人
            ["MYTHIC_FORM"] = ("monsters", "FOOL_BOSS.line.ki"),
            ["THE_MAGICIAN"] = ("monsters", "FOOL_BOSS.line.ki"),
            ["JUDGEMENT"] = ("monsters", "FOOL_BOSS.line.ki"),
            ["THE_LOVERS"] = ("monsters", "FOOL_BOSS.line.ki"),
        },
        // 用户口径：「拦掉所有原版抽牌、印牌、捞牌」
        BlocksVanillaDraw = true,
        // ★ 2026-11-14（用户）：「第九回合的费用应该够打虚空形态吧，有 2 张皇帝，上回合有 2 张星星，
        //   还有被遗忘的仪式和鬼火」——
        //   `星星`（TheStar）给的是**下回合** 3 点能量（`EnergyNextTurnPower`），而原版只在
        //   `CombatState.Players` 里的人身上兑现，影子玩家不在里面 ⇒ 这 6 点从来没到账。
        //   `HonorsNextTurnEnergyActs` 就是给这种「下回合能量」手动兑现的开关（本来是灵魂骨第二幕在用），
        //   塔罗愚是第三幕 ⇒ 这里声明第三幕。
        //   算一下第九回合：3（基础）+ 6（2 张星星）+ 7 + 7（2 张皇帝）+ 1（鬼火）= 24，
        //   而 16 张牌合计正好 24 费（被遗忘的仪式的 +3 要「本回合消耗过牌」才给，不计）⇒ 正好打完。
        HonorsNextTurnEnergyActs = new[] { 2 },
        KeepsNextTurnEnergyPower = true,   // 别删「星星」给的下回合能量，交给回合能量结算兑现
        SpecialLocByAct = new string?[] { null, null, "FOOL_BOSS.fool", null },
        SpecialLocDreadByAct = new string?[] { null, null, "FOOL_BOSS.fool_dread", null },
        SpecialPowerByAct = new Type?[] { null, null, typeof(Powers.BossFoolPower), null },
        SpecialPowerDreadByAct = new Type?[] { null, null, typeof(Powers.BossFoolPower), null },
        DreadUpgradesByAct = new List<Type>?[] { null, null, TarotFoolScript.DreadUpgradeTypes(), null },
        // 进阶 8：意外光滑的石头 + 奥利哈钢；进阶 9：**金刚杵**（用户 2026-11-14 订正，原为玉之剑；
        //   仍插在涅奥的祝福与闪亮口红之间）
        AscensionRelicsByAct = new List<(int MinAscension, int Act, Type Relic, Type? InsertBefore)>
        {
            (8, 3, typeof(MegaCrit.Sts2.Core.Models.Relics.OddlySmoothStone), null),
            (8, 3, typeof(MegaCrit.Sts2.Core.Models.Relics.Orichalcum), null),
            (9, 3, typeof(MegaCrit.Sts2.Core.Models.Relics.Vajra),
                   typeof(MegaCrit.Sts2.Core.Models.Relics.Anchor)),
        },
    };
#endif

#if STS2_111
    /// <summary>
    /// **观者 Boss 占位**（用户 2026-11-15）：「联动观者 mod，装了以后 boss 有可能为观者（暂时还没有设计），
    /// 但和愚者一样先设置好」。
    ///
    /// ⚠ 观者是**别的 mod 的角色**，我们编译期没有它的类型 ⇒ `CharacterType` 先填愚者占位，
    /// 真正的类型由 `Core.WatcherModPresence` 在运行期解析后写回（见 `RefreshWatcherCharacterType`）。
    /// 没装观者 mod 时这只 Boss 根本不会进候选表（`BossKeys.RosterFor` 里按 `WatcherModPresence.Installed` 过滤）。
    /// </summary>
    public static readonly BossDefinition Watcher = new()
    {
        Key = "WATCHER_DIVINITY",
                // ★ v0.2.1014（用户 2026-11-30：「削弱神格观，进阶 9 改为升级虔信（不再会获得手摇鼓）」）：
                //   进阶 9 的遗物「手摇鼓」删掉，改成升级她的「虔信」（`WatcherCards.Devotion`）。
                // ★★ v0.2.1396（用户 2026-12-18：「增强神格观，进阶 9 改为获得手摇鼓而非升级虔信」）：改回手摇鼓。
                // ★★★ v0.2.1402（用户 2026-12-18 晚：「不过进阶 9 的增强也**改回升级虔信**，不再获得手摇鼓」）：
                //   ⇒ **又改回 v0.2.1014 的版本**：进阶 9 = 升级「虔信」（`WatcherCards.Devotion`），
                //   手摇鼓不再发（`RefreshWatcherExtras` 也不再往 `AscensionRelicsByAct` 加那一行）。
                AscensionDisplay = new List<string> { "8: 警惕, 8: 旋身, 8: 欺瞒现实, 9: 虔信" },
                // ★ v0.2.875（用户：「欧米伽错误的获得了神格观进阶增强的手摇鼓」）：这里必须用**按幕**的表 ——
                //   红蓝观 / Ω观 是挂在 Watcher 主定义底下的变体，而**不带幕的** AscensionUpgrades/Relics`r
                //   在 VariantTakesOver 时照旧生效 ⇒ 神格观的进阶 8 升级与进阶 9 那份奖励会漏给那两只。
                //   按幕的表在 ShadowPlayerFactory 里带 if (def.VariantTakesOver(act)) continue; 闸门，正好。
                AscensionUpgradesByAct = new List<(int, int, Type)> { (8, 3, WatcherCards.Vigilance), (8, 3, WatcherCards.Swivel), (8, 3, WatcherCards.DeceiveReality), (9, 3, WatcherCards.Devotion) },
                AscensionRelicsByAct = new List<(int, int, Type, Type?)>(),
        VisualScene = "watcher",
        CharacterType = PlaceholderCharacterType,   // 占位，运行期会被替换
        // ⚠ 72 = 观者模组初始生命；再 +31 = **布质果实**（`LoomingFruit`，反编译 `CanonicalVars` = MaxHpVar(31)，
        //   原版靠 `AfterObtained` 给，影子玩家身上那件收不到该钩子 ⇒ 照「根除骨」的先例直接写进血量）。
        Hp = new[] { 103, 103, 103, 103 },
        // ★ 2026-11-15（用户口径）：「第 3 回合打出奇迹给自己 1 费，再加上**回合开始时的 2 费**，
        //   最少是 3 费」⇒ 每回合基础能量就是 **2**（多出来的来自奇迹 / 进神格的 3 点）。
        // ★ 2026-11-15（用户：「后面回合的能量都搞成 1 了」）：涅奥的祝福每回合 **−1 能量**，
        //   所以定义值要给 **3** ⇒ 实际每回合 2；第 1 回合再被灯笼 +1 ⇒ 3。
        Energy = new[] { 3, 3, 3, 3 },
        HandSize = new[] { 5, 5, 6, 6 },
        DeckByAct = new List<Type>?[] { null, null, WatcherScript.Deck(), null },
        RelicsByAct = new List<Type>?[] { null, null, WatcherScript.Relics(), null },
        ScriptByAct = new BossScript?[] { null, null, WatcherScript.Build(), null },
        // 手牌完全由剧本生成 ⇒ 拦掉原版抽牌（同塔罗愚）
        BlocksVanillaDraw = true,
        // 「进神格 +3 能量」记在 `NextTurnEnergyBonus` 里，要靠这条通道才真的进预算（三层 = act 索引 2）
        HonorsNextTurnEnergyActs = new[] { 2 },
        // 特殊效果「虔信」：玩家每打一张牌 +1 真言 / 她回合开始 −5（恐惧 −4）—— ★ v0.2.1402 改回 5/4（v0.2.1296~1401 是 6/5）/ 满 10 层退姿态 +力量进神格
        SpecialLocByAct = new string?[] { null, null, "WATCHER_BOSS.devotion", null },
        SpecialLocDreadByAct = new string?[] { null, null, "WATCHER_BOSS.devotion_dread", null },
        SpecialPowerByAct = new Type?[] { null, null, typeof(Powers.BossDevotionPower), null },
        SpecialPowerDreadByAct = new Type?[] { null, null, typeof(Powers.BossDevotionPower), null },
        // 三层**第二套观者设计「Ω观」**（用户 2026-11-16）：同角色、不同剧本/遗物/特殊效果。
        // 一幕只能放一套 `VariantsByAct`（下标 2 已经被「神格观」占着 ⇒ 神格观就是主定义本身），
        // 所以第二套挂在 `ExtraVariants`，判定顺序 = 先主定义（神格观），再按本表取第一个 Enabled 为真的。
        ExtraVariants = new Dictionary<int, List<BossVariant>>
        {
            // ★ v0.2.712（用户 2026-11-16）：**二层 1 号「印牌观」** —— 与神格观/Ω观同一个观者角色，
            //   第三套设计，挂在**第二幕**（`ExtraVariants[1]`）。特殊效果「操控现实」是**对玩家的削弱**
            //   （见 `Powers/BossMasterRealityPower.cs`）：玩家在战斗中生成的牌被降级、非衍生牌再加消耗。
            //   她自己的两张印牌（改造现实⇒惩恶 / 欺瞒现实⇒平安）的原版生成被拦掉，
            //   改由 `CharBossMonster` 在出牌后手动触发「创世之柱 / 武器库」。
            // ★ v0.2.746（用户 2026-11-17）：**一层 1 号「预见观」** —— 同一个观者角色的第五套设计，
            //   挂在**第一幕**（`ExtraVariants[0]`）。特殊效果「通晓万物」：她每次触发先见之明
            //   （恐惧模式 = 任何预见）就从被锁定玩家的**抽牌堆**随手弃 1 张。
            //   剧本 8 回合 + 6~8 循环；遗物 至纯之水 / 涅奥的祝福 / 美琅脂 / 手里剑；
            //   进阶 8 升 涅槃·心灵堡垒，进阶 9 升 碰撞连击·斩破命运；恐惧模式升级「迂回」。
            [0] = new List<BossVariant>
            {
                new BossVariant
                {
                    Key = "WATCHER_FORESIGHT",
                AscensionDisplay = new List<string> { "8: 涅槃, 8: 心灵堡垒, 9: 碰撞连击, 9: 斩破命运" },
                AscensionUpgrades = new List<(int, Type)> { (8, WatcherCards.Nirvana), (8, WatcherCards.MentalFortress), (9, WatcherCards.CutThroughFate), (9, WatcherCards.BowlingBash) },
                    Enabled = Core.BossLineups.WatcherForesightActive,
                    Deck = WatcherForesightScript.Deck(),
                    Relics = WatcherForesightScript.Relics(),
                    Script = WatcherForesightScript.Build(),
                    SpecialLoc = "WATCHER_FORESIGHT_BOSS.omniscience",
                    SpecialLocDread = "WATCHER_FORESIGHT_BOSS.omniscience_dread",
                    SpecialPower = typeof(Powers.BossOmnisciencePower),
                    SpecialPowerDread = typeof(Powers.BossOmnisciencePower),
                    DreadUpgrades = WatcherForesightScript.DreadUpgradeTypes(),
                    // 观者模组初始生命 72（这四件遗物里没有布质果实 ⇒ 主定义的 103 要减掉那 31）
                    HpBonus = 0,
                    BlocksVanillaDraw = true,
                },
                // ★ v0.2.9xx（用户 2026-11-23）：**一层 2 号「疾风观」** —— 同一个观者角色的第七套设计，
                //   挂在**第一幕**（`ExtraVariants[0]`，与预见观同幕，按 `BossLineups.WatcherFlurryActive()` 分辨）。
                //   特殊效果「疾风连击」：观者的「疾风连击」对玩家造成**未被格挡**伤害时，
                //   该玩家**下回合失去 1 能量**（可叠；崩坠「力竭」的同款，单张牌最多 1 层）。
                //   剧本 9 回合 + 6~9 循环；遗物 至纯之水 / 涅奥的祝福 / 手里剑 / **泪滴吊坠盒**；
                //   进阶 8 升 以手拒之·心灵堡垒，进阶 9 只升 **斋戒**（v0.2.914 起不再升供奉）。
                new BossVariant
                {
                    Key = "WATCHER_FLURRY",
                    AscensionDisplay = new List<string> { "8: 以手拒之, 8: 心灵堡垒, 9: 斋戒" },
                    AscensionUpgrades = new List<(int, Type)>
                    {
                        (8, WatcherCards.TalkToTheHand), (8, WatcherCards.MentalFortress),
                        // ★ v0.2.914（用户 2026-11-23「削弱，现在进阶 9 只升级斋戒，不再升级供奉」）
                        (9, WatcherCards.Fasting),
                    },
                    Enabled = Core.BossLineups.WatcherFlurryActive,
                    Deck = WatcherFlurryScript.Deck(),
                    Relics = WatcherFlurryScript.Relics(),
                    // ★ v0.2.906（用户 2026-11-23 截图：「她的泪滴吊坠盒呢」）：
                    //   遗物改成**运行期求值** —— 静态初始化那一瞬间观者模组可能还没加载，
                    //   `WatcherCards.T("TeardropLocket")` 会是 null 并被缓存 ⇒ 这件遗物静默不上身
                    //   （日志实证：v0.2.904 遗物=4，换成泪滴吊坠盒后 遗物=3）。
                    RelicsFactory = WatcherFlurryScript.Relics,
                    Script = WatcherFlurryScript.Build(),
                    SpecialLoc = "WATCHER_FLURRY_BOSS.flurry",
                    SpecialLocDread = "WATCHER_FLURRY_BOSS.flurry_dread",
                    SpecialPower = typeof(Powers.BossFlurryPower),
                    SpecialPowerDread = typeof(Powers.BossFlurryPower),
                    DreadUpgrades = WatcherFlurryScript.DreadUpgradeTypes(),
                    // 观者模组初始生命 72（这四件遗物里没有布质果实 ⇒ 主定义的 103 那 +31 不吃）
                    HpBonus = 0,
                    BlocksVanillaDraw = true,
                },
            },

            [1] = new List<BossVariant>
            {
                new BossVariant
                {
                    Key = "WATCHER_CREATE",
                AscensionDisplay = new List<string> { "8: 创世之柱, 8: 心灵堡垒, 9: 改造现实, 9: 供奉, 9: 义愤填膺" },
                AscensionUpgrades = new List<(int, Type)> { (8, WatcherCards.PillarOfCreation), (8, WatcherCards.MentalFortress), (9, WatcherCards.CarveReality), (9, WatcherCards.Consecrate), (9, WatcherCards.Indignation) },
                    Enabled = Core.BossLineups.WatcherCreateActive,
                    Deck = WatcherCreateScript.Deck(),
                    Relics = WatcherCreateScript.Relics(),
                    Script = WatcherCreateScript.Build(),
                    // 特殊效果「操控现实」：生成牌被降级、非衍生牌获得消耗
                    SpecialLoc = "WATCHER_BOSS.create_reality",
                    SpecialLocDread = "WATCHER_BOSS.create_reality_dread",
                    SpecialPower = typeof(Powers.BossMasterRealityPower),
                    SpecialPowerDread = typeof(Powers.BossMasterRealityPower),
                    BlocksVanillaDraw = true,
                    // 进阶 8 / 9 的升级写在剧本里（创世之柱 / 心灵堡垒；改造现实 / 供奉 / 义愤填膺）
                    // 血量：观者基础 72，没有布质果实 ⇒ 不加 HpBonus
                },
                // ★ v0.2.733（用户 2026-11-17）：**二层 2 号「保留观」** —— 与印牌观同幕，
                //   靠 `BossLineups.WatcherRetainActive()` 分辨这一场是谁。特殊效果「确立基础」：
                //   玩家回合结束时，被保留的牌本场耗能 +1，然后她按张数掉力量（恐惧版：去限制、不掉力量）。
                new BossVariant
                {
                    Key = "WATCHER_RETAIN",
                AscensionDisplay = new List<string> { "8: 心灵堡垒, 8: 欺瞒现实, 9: 改造现实" },
                AscensionUpgrades = new List<(int, Type)> { (8, WatcherCards.MentalFortress), (8, WatcherCards.DeceiveReality), (9, WatcherCards.CarveReality) },
                    Enabled = Core.BossLineups.WatcherRetainActive,
                    Deck = WatcherRetainScript.Deck(),
                    Relics = WatcherRetainScript.Relics(),
                    Script = WatcherRetainScript.Build(),
                    SpecialLoc = "WATCHER_RETAIN_BOSS.establishment",
                    SpecialLocDread = "WATCHER_RETAIN_BOSS.establishment_dread",
                    SpecialPower = typeof(Powers.BossEstablishmentPower),
                    SpecialPowerDread = typeof(Powers.BossEstablishmentPower),
                    // 观者模组初始生命 72（她这五件遗物里没有布质果实 ⇒ 主定义的 103 减掉 31）
                    HpBonus = 0,
                    BlocksVanillaDraw = true,
                    // 进阶 8 / 9 的升级写在剧本里（心灵堡垒 / 停顿 / 警惕；改造现实 / 旋转打击）
                },
            },
            [2] = new List<BossVariant>
            {
                new BossVariant
                {
                    Key = "WATCHER_OMEGA",
                AscensionDisplay = new List<string> { "8: 如水, 8: 心灵堡垒, 9: 点穴（第 6 / 11 回合）" },
                AscensionUpgrades = new List<(int, Type)> { (8, WatcherCards.LikeWater), (8, WatcherCards.MentalFortress) },
                    Enabled = Core.BossLineups.WatcherOmegaActive,
                    Deck = WatcherOmegaScript.Deck(),
                    Relics = WatcherOmegaScript.Relics(),
                    Script = WatcherOmegaScript.Build(),
                    // 特殊效果「斋戒」：欧米伽隔一回合触发一次（只在 5/7/9/11… 这些回合结算）、
                    // 点穴造成的伤害可以被格挡。
                    SpecialLoc = "WATCHER_OMEGA_BOSS.fasting",
                    SpecialLocDread = "WATCHER_OMEGA_BOSS.fasting_dread",
                    SpecialPower = typeof(Powers.WatcherFastingPower),
                    SpecialPowerDread = typeof(Powers.WatcherFastingPower),
                    // 观者模组初始生命 72（用户给的遗物里没有布质果实 ⇒ 主定义的 103 要减掉那 31）
                    HpBonus = 0,
                    BlocksVanillaDraw = true,
                    // 进阶 8 / 9 的升级写在剧本里（如水、心灵堡垒；第 6、11 回合的点穴）
                },
                // ★ v0.2.757（用户 2026-11-18）：**三层 3 号「红蓝观」**（设计 Key `WATCHER_RUSHDOWN` = 猛虎下山）。
                //   剧本 11 回合 + 第 12 回合起无限（`WatcherRushdownScript`）；遗物 至纯之水 / 涅奥的祝福 /
                //   泪滴吊坠盒 / 符文金字塔 / 音叉 / 布质果实 / 坚固钳子（布质果实 +31 最大生命 ⇒ 沿用主定义的 103）；
                //   特殊效果「节制」：每打出 12 张牌强制结束自己的回合并给她与友方 +2 力量。
                new BossVariant
                {
                    Key = "WATCHER_RUSHDOWN",
                AscensionDisplay = new List<string> { "8: 心灵堡垒, 8: 警惕, 9: 义愤填膺, 9: 腰带抽打, 9: 当头棒喝, 9: 供奉" },
                AscensionUpgrades = new List<(int, Type)> { (8, WatcherCards.MentalFortress), (8, WatcherCards.Vigilance), (9, WatcherCards.Indignation), (9, WatcherCards.Consecrate), (9, WatcherCards.Wallop) },
                    Enabled = Core.BossLineups.WatcherRushdownActive,
                    Deck = WatcherRushdownScript.Deck(),
                    Relics = WatcherRushdownScript.Relics(),
                    Script = WatcherRushdownScript.Build(),
                    SpecialLoc = "WATCHER_RUSHDOWN_BOSS.temperance",
                    SpecialLocDread = "WATCHER_RUSHDOWN_BOSS.temperance_dread",
                    SpecialPower = typeof(Powers.BossTemperancePower),
                    SpecialPowerDread = typeof(Powers.BossTemperancePower),
                    // 布质果实已经在遗物里 ⇒ 血量沿用主定义（观者 72 + 布质果实 31 = 103）
                    HpBonus = 31,
                    BlocksVanillaDraw = true,
                    DreadUpgrades = WatcherRushdownScript.DreadUpgradeTypes(),
                },
            },
        }
    };

    /// <summary>
    /// **★ v0.2.1014 的版本，v0.2.1402 又改回来了**（用户 2026-12-18 晚：「不过进阶 9 的增强也**改回升级虔信**，
    /// 不再获得手摇鼓」）：这里**不再**往 `Watcher.AscensionRelicsByAct` 加「手摇鼓（`Damaru`）」那一行 ——
    /// 进阶 9 的奖励在 `AscensionUpgradesByAct` 里，是升级她的「虔信」（`WatcherCards.Devotion`）。
    ///
    /// 保留这个方法名只是为了让三处调用点（`BossDefValidator` / `CharBossMonster.Descriptor` /
    /// `BossFrameTickPatch`）不用改；现在它只打一行日志便于核对。
    /// </summary>
    internal static void RefreshWatcherExtras()
    {
        try
        {
            if (!BossDefLogOnce.WatcherAsc9) { BossDefLogOnce.WatcherAsc9 = true; Logger.Log("[CharBoss] 观者 Boss：进阶 9 = 升级「虔信」（v0.2.1402 起不再发手摇鼓）"); }
        }
        catch { /* 忽略 */ }
    }

    /// <summary>
    /// 三层 2 号观者 Boss「**Ω观**」（用户 2026-11-16）—— 与「神格观」同角色、不同设计：
    /// 剧本走「阿尔法→贝塔→欧米伽」那套、特殊效果是「斋戒」（欧米伽隔一回合触发一次 / 点穴伤害可被格挡）。
    ///
    /// 用户给的全套：
    /// · 遗物：至纯之水、涅奥的祝福、永冻冰晶、空鸟笼、舵盘、钗、金刚杵（见 `WatcherOmegaScript.Relics()`）；
    /// · １２ 回合剧本 + 9～12 循环（`WatcherOmegaScript`）；
    /// · 进阶 8：升级**如水 / 心灵堡垒**；进阶 9：只升级**第 6 / 11 回合的点穴**（写在剧本里）。
    /// </summary>
    public static readonly BossDefinition WatcherOmega = new()
    {
        Key = "WATCHER_OMEGA",
        VisualScene = "watcher",
        CharacterType = PlaceholderCharacterType,   // 占位，运行期会被替换
        // 观者模组初始生命 72（用户给的遗物里没有布质果实 ⇒ 不加 +31）
        Hp = new[] { 72, 72, 72, 72 },
        // ⚠ 每回合能量由剧本逐回合写死（用户只在个别牌后标「（没费）」，其它牌都要打得出来），
        //    这里的值只是「剧本没写时的兜底」。
        Energy = new[] { 3, 3, 3, 3 },
        HandSize = new[] { 5, 5, 6, 6 },
        DeckByAct = new List<Type>?[] { null, null, WatcherOmegaScript.Deck(), null },
        RelicsByAct = new List<Type>?[] { null, null, WatcherOmegaScript.Relics(), null },
        ScriptByAct = new BossScript?[] { null, null, WatcherOmegaScript.Build(), null },
        BlocksVanillaDraw = true,
        // 特殊效果「斋戒」：欧米伽隔一回合触发一次（5/7/9/11…）、点穴造成的伤害可以被格挡。
        SpecialLocByAct = new string?[] { null, null, "WATCHER_OMEGA_BOSS.fasting", null },
        SpecialLocDreadByAct = new string?[] { null, null, "WATCHER_OMEGA_BOSS.fasting_dread", null },
        SpecialPowerByAct = new Type?[] { null, null, typeof(Powers.WatcherFastingPower), null },
        SpecialPowerDreadByAct = new Type?[] { null, null, typeof(Powers.WatcherFastingPower), null }
    };
    /// <summary>运行期把观者的真实 `CharacterModel` 类型写回占位定义（找不到就保持愚者占位）。</summary>
    internal static void RefreshWatcherCharacterType()
    {
        try
        {
            var type = WatcherModPresence.CharacterType();
            if (type != null && Watcher.CharacterType != type)
            {
                Watcher.CharacterType = type;
                Logger.Log($"[CharBoss] 观者 Boss：角色类型已换成 {type.FullName}");
            }
            if (type != null && WatcherOmega.CharacterType != type)
            {
                WatcherOmega.CharacterType = type;
                Logger.Log($"[CharBoss] Ω观：角色类型已换成 {type.FullName}");
            }
        }
        catch (Exception e) { Logger.Log("[CharBoss] 观者 Boss 角色类型解析失败: " + e.Message); }
    }
#endif
    /// <summary>按角色逐个列出，索引与 <c>CharBossEncounters</c> 的映射表一致。</summary>
    public static readonly BossDefinition[] ByCharacter =
    {
        Ironclad, Silent, Defect, Necrobinder, Regent,
#if STS2_111
#if STS2_113
        Fool,
#endif
        Watcher,
#endif
    };

    /// <summary>按 Key 索引（日志/调试用）。</summary>
    public static readonly IReadOnlyDictionary<string, BossDefinition> All =
        new Dictionary<string, BossDefinition>
        {
            [Ironclad.Key] = Ironclad,
            [Silent.Key] = Silent,
            [Defect.Key] = Defect,
            [Necrobinder.Key] = Necrobinder,
            [Regent.Key] = Regent,
#if STS2_111
#if STS2_113
            [Fool.Key] = Fool,
#endif
            [Watcher.Key] = Watcher,
#endif
        };
}
