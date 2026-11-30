using System;
using System.Collections.Generic;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Cards;
using MegaCrit.Sts2.Core.Models.Relics;
using CharacterBosses.Relics;

namespace CharacterBosses.Core;

/// <summary>
/// 三层 3 号 铁甲战士 Boss「**添柴战**」（设计 Key <c>IRONCLAD_EMBER</c>，用户 2026-11-29 转述的粉丝投稿）。
/// 设计原稿：<c>docs/plans/boss-ironclad-ember.md</c>（§1 用户原话是唯一权威）。
///
/// 特殊效果「灰烬之灵」（<see cref="Powers.EmberSpiritPower"/>）：
///   · 普通模式：**你**（每位真人玩家）消耗堆里的每张牌，也会让她的「灰烬打击」+1 点伤害；
///   · 恐惧模式：每张 +3（= 与灰烬打击原本「每张 +3」一致）。
///   她**自己**消耗堆的那部分由原版公式自带（`6 + 3 × 她的消耗堆张数`），我们不重复加。
///
/// 剧本 9 回合，之后 **7～9 循环**（`LoopFrom = 7`）。
///
/// ## 能量账（逐回合，全部按「剧本惯例」写死）
/// 基础 <c>Energy = 3</c>（定义 4 − 涅奥的祝福 1）。遗物里两件会给能量：
///   · **吊灯**（`Chandelier`）：第 **3** 回合 +3 ⇒ 第 3 回合实际 6 费。
///     这一笔**有桥**（`BossHookBridge.ChandelierEnergyBonusAtTurnStart`，`PrepareTurn` 里补进预算）
///     ⇒ 剧本里不用写，写 `<c>Energy = 3</c>` 就行。
///   · **烛台**（`Candelabra`）：第 **2** 回合 +2 ⇒ 第 2 回合实际 5 费。
///     ⚠ 这一笔**没有桥**（影子玩家收不到原版 `AfterSideTurnStart`，而且之后 `pcs.Energy = …`
///     会把到账的能量硬覆盖掉）⇒ **写进剧本**（第 2 回合 `Energy = 5`），否则规划与实际对不上。
///
/// ⚠ 第 1 回合写 **5 费**（本任务的明确要求「第 1 回合给足能打出 5 张」）。
///   注意这是**规划期**要的数字：那一刻「疯狂科学」还没打出去、`CuriousPower`（能力牌 −1 费）还没上身，
///   所以规划器按卡面算「岩石铠甲 1 费 ×2」，5 张合计 1+1+1+1+1 = 5 才排得满；
///   而**真正扣费**只有 3（疯狂科学 1 + 两张岩石铠甲各 0）。
///   设计稿 §1 那一回合写的是「防御、防御（没费）」—— 若想还原那句，把这一回合的 `Energy` 改成 3 即可
///   （那样两张防御会被判成「费不够」而不打）。
///
/// ## 「添柴」的印牌（用户原话：「壁垒+和岿然不动+ 是添柴印出来的」）
/// 由 <c>Patches/EmberStokePatch</c> 接管 `Stoke.OnPlay`：
///   · **消耗**哪几张由 `ScriptCard.ExhaustWith` 点名（统一走 `Core/BossPurify` 那条管线，**不重复消耗**）；
///   · **印**哪几张由 `ScriptCard.PrintsUpgradedToHand` 点名（升级状态跟这张添柴自己一致：
///     第 2 回合是「添柴+」⇒ 印「壁垒+/岿然不动+」；第 6 回合是未升级的「添柴」⇒ 印「欺凌」×2，
///     与设计稿逐字一致）。
/// </summary>
public static class EmberIroncladScript
{
    /// <summary>常规回合能量（第 3 回合的「吊灯 +3」由 `BossHookBridge` 补，不由这里给；第 2 回合的「烛台 +2」只能写死，见该回合注释）。</summary>
    private const int Energy = 3;

    /// <summary>第 1 回合的能量（见类注释：规划期要 5 才排得满 5 张，实扣 3）。</summary>
    private const int EnergyTurn1 = 5;

    public static BossScript Build()
    {
        var turns = new List<BossTurn>
        {
            new()
            {
                Note = "1. 疯狂科学+（能力牌 −1 费）、岩石铠甲、岩石铠甲（疯狂科学生效后两张都是 0 费）、防御、防御",
                // 见类注释的「能量账」：这一回合给 5 是为了让规划器把 5 张都排进去。
                Energy = EnergyTurn1,
                Cards = Cards(
                    C<MadScience>(true),        // 疯狂科学+（剧本里配成「能力牌」+「好奇」⇒ CuriousPower 1）
                    C<StoneArmor>(), C<StoneArmor>(),
                    C<DefendIronclad>(), C<DefendIronclad>()),
            },
            new()
            {
                Note = "2. 添柴+（消耗 2 张打击；印出壁垒+、岿然不动+）、壁垒+、岿然不动+",
                // 能量账：添柴+ 1 + 壁垒+ 2（能力牌 3 − 疯狂科学 1）+ 岿然不动+ 2 = 5。
                //
                // ⚠ 这 5 费里含**烛台**（`Candelabra`，卡面「第 2 回合 +2 能量」）的 2 点，
                //   但**必须写进剧本**：吊灯有专门的桥（`BossHookBridge.ChandelierEnergyBonusAtTurnStart`，
                //   `PrepareTurn` 里补进预算），**烛台没有** —— 它的钩子是 `AfterSideTurnStart` +
                //   `participants.Contains(Owner.Creature)`，对影子玩家不派发，而且那之后
                //   `pcs.Energy = …` 会把任何到账的能量硬覆盖掉（与吊灯同一个坑）。
                //   ⇒ 这一回合直接按「3 + 2 = 5」写死，规划与实扣才一致。
                //   （第 3 回合的吊灯 +3 不用写，那条已经有桥。）
                Energy = 5,
                Cards = Cards(
                    C<Stoke>(true, exhaustWith: new[] { typeof(StrikeIronclad), typeof(StrikeIronclad) },
                                  prints: new[] { typeof(Barricade), typeof(Impervious) }),
                    C<Barricade>(true, "ai"),      // 添柴印出来的（不在卡组里）
                    C<Impervious>(true, "ai"),
                    Hold<StrikeIronclad>("被消耗"), // 被这张添柴+ 烧掉，不打出
                    Hold<StrikeIronclad>("被消耗")),
            },
            new()
            {
                // ★ v0.2.1014（用户 2026-11-30）：「修改 3、4 回合的意图（没提到的不改）：
                //   3. 打击、双重打击、袖里乾坤、灰烬打击；4. 全身撞击、腐化+、无惧疼痛+」
                Note = "3. 打击、双重打击、袖里乾坤（3 小刀）、灰烬打击（吃她消耗堆 + 你消耗堆的加成）",
                // 能量账：打击 1 + 双重打击 1 + 袖里乾坤 2 + 灰烬打击 1 = 5 ≤ 3（剧本）+ 3（吊灯）= 6 ✔
                Energy = Energy,
                Cards = Cards(
                    C<StrikeIronclad>(), C<TwinStrike>(), C<UpMySleeve>(), C<AshenStrike>()),
            },
            new()
            {
                Note = "4. 全身撞击、腐化+、无惧疼痛+",
                // 能量账：全身撞击 1 + 腐化 2（能力 3 − 1）+ 无惧疼痛 0（能力 1 − 1）= 3 ✔
                // ⚠ 全身撞击的伤害 = 她**出手那一刻**身上的格挡；第 2 回合的壁垒+ 会把它留到这里
                //   （`BossScriptPlanner.TurnStartBlockOf` 里带壁垒就按当前格挡算）。
                Energy = Energy,
                Cards = Cards(C<BodySlam>(), C<Corruption>(true), C<FeelNoPain>(true)),
            },
            new()
            {
                Note = "5. 洗牌。防御、防御、袖里乾坤（腐化+ 之后技能牌 0 费）",
                Energy = Energy,
                ShuffleDrawPile = true,
                Cards = Cards(C<DefendIronclad>(), C<DefendIronclad>(), C<UpMySleeve>()),
            },
            new()
            {
                Note = "6. 灰烬打击、添柴（消耗打击与全身撞击，印出 2 张欺凌）、欺凌×2",
                // 能量账：灰烬打击 1 + 添柴 0（腐化+）+ 欺凌 0×2 = 1 ✔
                Energy = Energy,
                Cards = Cards(
                    C<AshenStrike>(),
                    C<Stoke>(false, exhaustWith: new[] { typeof(StrikeIronclad), typeof(BodySlam) },
                                   prints: new[] { typeof(Bully), typeof(Bully) }),
                    C<Bully>(false, "ai"), C<Bully>(false, "ai"),
                    Hold<StrikeIronclad>("被消耗"),
                    Hold<BodySlam>("被消耗")),
            },
            new()
            {
                Note = "7. 双重打击。洗牌。欺凌×2",
                // ⚠ 设计稿的「洗牌」落在**回合中**（双重打击之后）；我们的 `ShuffleDrawPile` 只在**回合开始**
                //   洗一次。用户原话：「7~9回合的循环有点儿乱，经常有回合内洗牌。不过不用特别在意，
                //   毕竟这个也没什么影响」⇒ 按回合开始洗处理。
                Energy = Energy,
                ShuffleDrawPile = true,
                Cards = Cards(C<TwinStrike>(), C<Bully>(false, "ai"), C<Bully>(false, "ai")),
            },
            new()
            {
                Note = "8. 灰烬打击、双重打击。洗牌。欺凌",
                Energy = Energy,
                ShuffleDrawPile = true,
                Cards = Cards(C<AshenStrike>(), C<TwinStrike>(), C<Bully>(false, "ai")),
            },
            new()
            {
                Note = "9. 双重打击。洗牌。灰烬打击、欺凌×2",
                Energy = Energy,
                ShuffleDrawPile = true,
                Cards = Cards(C<AshenStrike>(), C<TwinStrike>(),
                              C<Bully>(false, "ai"), C<Bully>(false, "ai")),
            },
        };

        return new BossScript
        {
            Turns = turns,
            // 用户原话：「之后 7~9 回合循环」⇒ 从第 7 回合起、每 3 个回合一段。
            //（任务里括号写的 `LoopFrom = 6` 会把这个循环错位成 7/8/6/7/8…，见 <see cref="BossScript.TurnAt"/> 的取模。）
            LoopFrom = 7,
            LoopLength = 3,
        };
    }

    /// <summary>
    /// 卡组（用户清单，设计稿 §1）。
    ///
    /// 15 张 = 清单里的 14 张 + **灰烬打击**（用户清单没写它，但她第 4/6/8/9 回合都在打它，
    /// 任务里也写明「卡组 15 张」⇒ 少的就是这一张）。
    /// 「腐化 / 无惧疼痛 / 添柴」在剧本里一律是升级版（所以卡组里按未升级登记，与其它 Boss 同一套写法）。
    /// </summary>
    public static List<Type> Deck() => new()
    {
        typeof(MadScience),        // 疯狂科学（剧本里是 +；配成「能力牌」+「好奇」⇒ 能力牌 −1 费）
        typeof(StoneArmor), typeof(StoneArmor),   // 岩石铠甲 ×2（能力牌 ⇒ 疯狂科学 生效后 0 费）
        typeof(Corruption),        // 腐化（剧本里是 +）
        typeof(FeelNoPain),        // 无惧疼痛（剧本里是 +）
        typeof(Stoke),             // 添柴（剧本里第 2 回合那张是 +）
        typeof(TwinStrike),        // 双重打击
        typeof(BodySlam),          // 全身撞击
        typeof(AshenStrike),       // 灰烬打击（= 本设计的主角牌）
        typeof(StrikeIronclad), typeof(StrikeIronclad), typeof(StrikeIronclad),   // 打击 ×3
        typeof(DefendIronclad), typeof(DefendIronclad),                           // 防御 ×2
        typeof(UpMySleeve),        // 袖里乾坤（静默猎手牌：生成 3 张小刀，走本模组的小刀管线）
    };

    /// <summary>
    /// 遗物（用户清单 8 件）：燃烧之血 / 涅奥的祝福 / 吊灯 / 准备背包 / **禁忌魔典** / 烛台 / 钻石头冠 / 摆动球。
    ///
    /// ⚠ **禁忌魔典在游戏里不是遗物，是一张卡**（`FORBIDDEN_GRIMOIRE`，亡灵契约师 · 2 费 · 远古牌，
    ///   效果「战斗结束时可以从牌组里移除一张牌」）。`game-object-lookup.tsv` 里 kind=1（卡）而不是 2（遗物），
    ///   `MegaCrit.Sts2.Core.Models.Relics` 里也没有这个类型 ⇒ 按本模组处理同一个设计稿用词的先例
    ///   （`docs/plans/boss-ironclad-boulder.md` 里「禁忌魔典」也是这么落到 **尘封魔典** `DustyTome` 的），
    ///   这里用「尘封魔典」占第 5 件。两者都是「战斗外才生效」的古籍遗物 ⇒ 战斗内零影响。
    /// </summary>
    public static List<Type> Relics() => new()
    {
        typeof(BurningBlood),        // 燃烧之血（起始）
        typeof(NeowBlessing),        // 涅奥的祝福（第 2 件，所有 Boss 都带）
        typeof(Chandelier),          // 吊灯：第 3 回合 +3 能量
        typeof(BagOfPreparation),    // 准备背包
        typeof(DustyTome),           // 尘封魔典（设计稿写「禁忌魔典」—— 游戏里那张是卡，见上）
        typeof(Candelabra),          // 烛台：第 2 回合 +2 能量
        typeof(DiamondDiadem),       // 钻石头冠：战斗开始 20 格挡 + 2 层残影
        typeof(Pendulum),            // 摆动球
    };

    /// <summary>
    /// 这一场是不是「添柴战」的特殊效果（变体经由 `SpecialPowerForAct` 解析，控台点名 / 读档都对）。
    ///
    /// ⚠ 「疯狂科学」在**事件机**（`DEFECT_EVENT`）的剧本里也有一张，而那张要配成
    ///   「技能牌 + 无 rider」（见 `BossScriptRunner.BuildHand` 里 `MAD_SCIENCE` 那段）。
    ///   所以那张牌的配置必须按 Boss 分叉 —— 两个入口共用这一个判据。
    /// </summary>
    internal static bool IsEmberMadScience(Monsters.CharBossMonster? boss)
    {
        try { return boss?.Def?.SpecialPowerForAct(boss.ActIndex) == typeof(Powers.EmberSpiritPower); }
        catch { return false; }
    }

    /// <summary>
    /// **「疯狂科学」的运行时配置**（关键，否则她打这张牌会直接抛异常）。
    ///
    /// 反编译 `MadScience`（0.111 / 0.113 一致）：它其实是**事件「修补时间」给的卡**，
    /// 真正的效果由两个字段决定，而这两个字段**在事件里由玩家选**：
    /// <code>
    /// public CardType TinkerTimeType { get; set; }        // 这张牌是 攻击 / 技能 / 能力
    /// public TinkerTime.RiderEffect TinkerTimeRider { get; set; }   // 附带的效果
    /// public override CardType Type => TinkerTimeType;    // 出厂默认 = None
    /// OnPlay: switch (TinkerTimeType) { Attack…; Skill…; Power => ExecutePower(); default => throw ArgumentOutOfRangeException }
    /// </code>
    /// ⇒ 直接 `CreateCard` 出来的那张 `TinkerTimeType == CardType.None`，
    ///   她真打出去会在 `OnPlay` 里抛异常。
    ///
    /// 用户对本设计的口径是「**所有能力牌的耗能减少1**」⇒ 配成
    ///   `TinkerTimeType = Power`（这张牌本身是能力牌）+ `RiderEffect.Curious`
    ///   （`CuriousPower.TryModifyEnergyCostInCombat`：**能力牌**费用 −Amount，而 `CuriousReduction` = 1）。
    /// 这正好解释了设计稿里「岩石铠甲（0费）」—— 岩石铠甲是**能力牌**（1 费），被它减成 0。
    ///
    /// ⚠ rider **不能**是 Chaos：它在 `CardFactory.GetDistinctForCombat` 返回空时会 `.First()` 抛异常
    ///   （事件机那张牌踩过，见 `BuildHand` 里的注释）；Curious 走 `ExecutePower` 分支，不碰 CardFactory。
    /// </summary>
    internal static void ConfigureMadScience(CardModel? card, Monsters.CharBossMonster? boss)
    {
        try
        {
            if (card == null) return;
            if (!IsEmberMadScience(boss)) return;      // 事件机那张走原样（技能牌 + None）

            var mad = card as MadScience;
            if (mad == null) return;

            mad.TinkerTimeType = CardType.Power;
            mad.TinkerTimeRider = MegaCrit.Sts2.Core.Models.Events.TinkerTime.RiderEffect.Curious;
            Logger.Log("[CharBoss] 添柴战：疯狂科学 配成「能力牌 + 好奇」⇒ 打出后获得 CuriousPower 1（所有能力牌 −1 费）");
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 添柴战：配置疯狂科学失败（她打这张牌时会抛异常）: " + e.Message);
        }
    }

    // ── 小工具 ──────────────────────────────────────────────

    private static List<ScriptCard> Cards(params ScriptCard[] cards) => new(cards);

    private static ScriptCard C<T>(bool upgraded = false, string from = "deck") where T : CardModel
        => new() { Card = typeof(T), Upgraded = upgraded, From = from };

    /// <summary>「添柴」这种：接管它消耗哪几张（`ExhaustWith`）+ 印哪几张（`PrintsUpgradedToHand`）。</summary>
    private static ScriptCard C<T>(bool upgraded, Type[] exhaustWith, Type[] prints) where T : CardModel
        => new()
        {
            Card = typeof(T),
            Upgraded = upgraded,
            From = "deck",
            ExhaustWith = exhaustWith,
            PrintsUpgradedToHand = prints,
        };

    /// <summary>
    /// 这张牌**不打出**，而是被本回合「添柴」点名消耗掉（留在手里、压暗）。
    /// `ReasonOverride` 只影响百科那一列的文字：设计稿写的就是「打击×2（被消耗）」。
    /// </summary>
    private static ScriptCard Hold<T>(string reason) where T : CardModel
        => new() { Card = typeof(T), From = "deck", HoldInstead = true, ReasonOverride = reason };
}
