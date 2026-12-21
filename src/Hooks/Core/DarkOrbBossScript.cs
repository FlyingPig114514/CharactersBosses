using System;
using System.Collections.Generic;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Cards;
using MegaCrit.Sts2.Core.Models.Relics;
using CharacterBosses.Relics;

namespace CharacterBosses.Core;

/// <summary>
/// 第一幕「**黑球机**」（故障机器人 · 暗黑充能球轴）—— **v0.2.1531 全面重做**（用户 2026-12-21 口述，
/// 逐字原话见 `docs/plans/boss-defect-blackorb-redo.md` §1）。
///
/// 旧的「冷却剂」特殊效果整条删掉，换成「**群起攻之**」（`Powers/BossRatPackPower.cs`）：
/// 战斗开始时 3 只双尾鼠为了她那块「天选芝士」来**帮玩家**（= 玩家的宠物）；
/// 玩家身上也有天选芝士的话，她倒下后它们就转过来打玩家。
///
/// 能量账（每回合基础 = 定义 3 − 涅奥的祝福 1 = **2**；新遗物表里已经没有低语耳环了）：
///   · **充电**（`ChargeBattery`）下回合 +1 能量 ⇒ 第 2 / 7 / 9 回合的起始能量是 **3**；
///   · **超临界态**（`Supercritical`，0 费）+4 能量 ⇒ 第 3 回合 2+4=6；
///   · **双倍能量+**（`DoubleEnergy` 升级后 **0 费**）把当时能量翻倍 ⇒ 第 5 回合 2→4；
///   · **分离**（`Sunder`，3 费）**击杀宠物 → +3 能量**（原版 Fatal 效果）⇒
///     第 2 / 7 / 9 回合里它打死一只双尾鼠之后，后面那些「有费就出」的牌（双持 1、缓冲+ 2、打击 1）才付得起。
///     ⚠ 「击杀宠物也算击杀」这条：`BossRatPackPower`（双尾鼠是我们的**玩家宠物**）在规划期由
///     `BossScriptPlanner` 认「场上有双尾鼠 ⇒ 分离 +3 能量」，意图与伤害预览跟着一起变（用户要求）。
///
/// 循环：**7～10** 回合。
/// </summary>
public static class DarkOrbBossScript
{
    public static BossScript Build()
    {
        var turns = new List<BossTurn>
        {
            // 1：启动流程(0) + 漆黑(1) + 充电(1) = 2
            Turn("启动流程、漆黑（生成黑暗球）、充电（下回合 +1 能量）", 1,
                C<BootSequence>(), C<Darkness>(), C<ChargeBattery>()),

            // 2：起始 3 能量（上回合充电 +1）
            //    分离(3) → 击杀一只双尾鼠 +3 → 双持(1) → 缓冲+(2) → 第二张缓冲+ 没费不出
            //    ★ v0.2.1544（用户 2026-12-22「削弱黑球机，**降级所有分离**，进阶 9 改为升级 3、5、9 回合的分离」）：
            //   基础难度下**所有分离都不再是升级版**；升到进阶 9 才升 3 / 5 / 9 回合那三张（按张标）。
            Turn("分离（击杀双尾鼠 +3 能量）、双持（复制缓冲+，有费就出）、缓冲+（有费就出）；第二张缓冲+不出", 2,
                C<Sunder>(), C<DualWield>(wouldPlayIfEnergy: true), C<MegaCrit.Sts2.Core.Models.Cards.Buffer>(true, wouldPlayIfEnergy: true),
                C<MegaCrit.Sts2.Core.Models.Cards.Buffer>(true, holdInstead: true)),

            // 3：超临界态(0，+4) → 漆黑(1) → 分离(3)｜**进阶 9 起分离升级**
            Turn("超临界态（+4 能量）、漆黑、分离", 3,
                C<Supercritical>(), C<Darkness>(), C<Sunder>(upgradeMinAscension: 9)),

            // 4：热修复(0，本回合 +2 集中) + 打击(1) + 光束射线(0)
            Turn("热修复（本回合 +2 集中）、打击、光束射线", 4,
                C<Hotfix>(), C<StrikeDefect>(), C<BeamCell>()),

            // 5：双倍能量+(0，能量翻倍 2→4) → 全息影像(1) → 分离(3)；笨拙是诅咒打不出｜**进阶 9 起分离升级**
            Turn("双倍能量+（能量翻倍）、全息影像、分离、笨拙（诅咒，打不出）", 5,
                C<DoubleEnergy>(true), C<Hologram>(), C<Sunder>(upgradeMinAscension: 9), C<Clumsy>()),

            // 6：遗传算法(1，剧本写死 15 格挡) + 高速脱离(0) + 充电(1)
            Turn("遗传算法（15 点格挡）、高速脱离（塞晕眩）、充电", 6,
                C<GeneticAlgorithm>(blockOverride: 15), C<BoostAway>(), C<ChargeBattery>()),

            // 7：与第 2 回合同（起始 3 能量，来自第 6 回合的充电）｜分离**不再**随进阶升级
            Turn("分离（击杀双尾鼠 +3 能量）、双持（复制缓冲+，有费就出）、缓冲+（有费就出）；第二张缓冲+不出", 7,
                C<Sunder>(), C<DualWield>(wouldPlayIfEnergy: true), C<MegaCrit.Sts2.Core.Models.Cards.Buffer>(true, wouldPlayIfEnergy: true),
                C<MegaCrit.Sts2.Core.Models.Cards.Buffer>(true, holdInstead: true)),

            // 8：漆黑(1) + 充电(1) + 光束射线(0)
            Turn("漆黑、充电、光束射线", 8,
                C<Darkness>(), C<ChargeBattery>(), C<BeamCell>()),

            // 9：高速脱离(0) → 分离(3，击杀 +3) → 打击(1)（起始 3 能量，来自第 8 回合的充电）｜**进阶 9 起分离升级**
            Turn("高速脱离、分离（击杀双尾鼠 +3 能量）、打击", 9,
                C<BoostAway>(), C<Sunder>(upgradeMinAscension: 9), C<StrikeDefect>()),

            // 10：漆黑(1) + 充电(1) + 晕眩（上回合高速脱离塞的状态牌，打不出）
            Turn("漆黑、充电、晕眩（状态牌，打不出）", 10,
                C<Darkness>(), C<ChargeBattery>(), C<Dazed>(false, "status")),
        };

        return new BossScript
        {
            Turns = turns,
            LoopFrom = 7,     // 用户：「之后 7～10 循环」
            LoopLength = 4,
        };
    }

    /// <summary>卡组（把剧本里出现过的牌按需要的张数收集起来，共 16 张）。</summary>
    public static List<Type> Deck() => new()
    {
        typeof(BootSequence),                 // 启动流程
        typeof(Darkness),                     // 漆黑
        typeof(ChargeBattery),                // 充电
        typeof(Sunder),                       // 分离
        typeof(DualWield),                    // 双持
        typeof(MegaCrit.Sts2.Core.Models.Cards.Buffer), typeof(MegaCrit.Sts2.Core.Models.Cards.Buffer),       // 缓冲+ ×2（剧本里两张都是升级版）
        typeof(Supercritical),                // 超临界态
        typeof(Hotfix),                       // 热修复
        typeof(StrikeDefect),                 // 打击
        typeof(BeamCell),                     // 光束射线
        typeof(DoubleEnergy),                 // 双倍能量+（剧本里是升级版：0 费）
        typeof(Hologram),                     // 全息影像
        typeof(Clumsy),                       // 笨拙（诅咒）
        typeof(GeneticAlgorithm),             // 遗传算法
        typeof(BoostAway),                    // 高速脱离
    };

    /// <summary>
    /// 遗物（用户 2026-12-21 新清单）：破损核心、涅奥的祝福、**天选芝士**、**船舵**（梨）。
    ///   · 破损核心 `CrackedCore`：战斗开始 1 个闪电球（`BossHookBridge` 已实现）；
    ///   · 涅奥的祝福：所有 Boss 的第 2 件（已实现，−1 能量 + 血量加成）；
    ///   · **天选芝士 `ChosenCheese` + 梨 `Pear`**：都是「拾起时 +最大生命值」的局外遗物
    ///     （芝士 +7 / 梨 +10，用户口径「你把故障机器人的血上限 +7…再加个梨，血上限再额外 +10」）
    ///     ⇒ 影子玩家收不到拾起钩子，这两笔**直接算进 `BossDefs.Defect.Hp`**（第 1 幕 75 + 17 = 92），
    ///     这里保留遗物本体只为状态栏显示；
    ///   · **船舵 `CaptainsWheel`**：第 3 回合开始时（格挡被清掉那一刻）获得 18 点格挡 ——
    ///     原版钩子对影子玩家不生效 ⇒ 见 `BossHookBridge.CaptainsWheelBlockAtTurnStart`。
    ///   ★ 用户明确「**移除战纹涂料**」；旧的「面包 / 共生病毒」也随重做一起去掉。
    /// </summary>
    public static List<Type> Relics() => new()
    {
        typeof(CrackedCore),      // 破损核心：战斗开始 1 个闪电球
        typeof(NeowBlessing),     // 涅奥的祝福（已在身上时跳过）
        typeof(ChosenCheese),     // 天选芝士：血上限 +7（算在 Hp 里）
        typeof(Pear),             // 梨：血上限 +10（算在 Hp 里）
        typeof(CaptainsWheel),    // 船舵：第 3 回合开始获得 18 点格挡
    };

    private static BossTurn Turn(string note, int turnIndex, params ScriptCard[] cards)
        => new()
        {
            Note = string.IsNullOrWhiteSpace(note) ? string.Empty : $"{turnIndex}. {note}",
            Cards = new List<ScriptCard>(cards),
            // ★ v0.2.1531：**不再写死逐回合能量** —— 新剧本的能量全部来自
            //   充电（下回合 +1）/ 超临界态（+4）/ 双倍能量+（翻倍）/ 分离（击杀 +3）
            //   ⇒ 交回给「本回合真实能量」（`BossScriptPlanner` 会按 pcs.Energy 起算）。
        };

    /// <summary>剧本里的一张牌。</summary>
    private static ScriptCard C<T>(bool upgraded = false, string from = "deck", int blockOverride = 0,
                                   bool wouldPlayIfEnergy = false, bool holdInstead = false,
                                   int upgradeMinAscension = 0)
        where T : CardModel
        => new()
        {
            Card = typeof(T), Upgraded = upgraded, From = from, BlockOverride = blockOverride,
            WouldPlayIfEnergy = wouldPlayIfEnergy, HoldInstead = holdInstead,
            UpgradeMinAscension = upgradeMinAscension,
        };
}
