using System;
using System.Collections.Generic;
using MegaCrit.Sts2.Core.Models.Cards;
using MegaCrit.Sts2.Core.Models.Relics;
using CharacterBosses.Relics;

namespace CharacterBosses.Core;

/// <summary>
/// 静默猎手（二层：**涂毒猎**）的剧本。用户设计，原话要点记在这里免得后面改乱：
///
///   · 遗物：蛇之戒指、涅奥的祝福、烘焙手套、锚。
///     ★★ v0.2.1529（用户 2026-12-21：「**削弱涂毒猎**……**移除其异蛇头骨**，进阶 9 改为升级连续反弹
///       和**获得异蛇头骨**」）⇒ 异蛇头骨（`SneckoSkull`）从常备遗物里删掉，
///       改成**进阶 9 才给**（`BossDefs.Silent` 的 `AscensionRelicsByAct` 那一行）。
///   · 烘焙手套（<c>ToastyMittens</c>）= **烧牌**：原版实现是
///     <c>AfterPlayerTurnStart</c> → <c>CardSelectCmd.FromHand(ExhaustSelectionPrompt, 1)</c> → <c>CardCmd.Exhaust</c>，
///     也就是每回合开始从手牌**消耗 1 张**。剧本里用 <c>Burned</c> 点名"这回合烧哪张"
///     （登记成优先消耗，免得自动选择器乱烧要打的牌）。
///   · 第 1～7 回合烧掉：打击 ×4、防御 ×3；洗牌后（8～10 回合）只烧小刀。
///   · 消耗牌（尖啸/背刺/**蜃景**/狩猎）与能力牌（涂毒/毒雾/无尽刀刃）不参与洗牌 →
///     洗牌后剩余 9 张：防御 ×2、生存者、中和+、带毒刺击、匕首雨、回响斩击、连续反弹、偏折。
///     （★ v0.2.1529：第 7 回合那张**刀刃之舞**换成**蜃景** `Mirage` —— 她也是 `Exhaust` 牌，
///       所以「洗牌后剩余 9 张」这本账不用改。）
///   · 连续反弹是「奇巧」牌：被生存者丢弃时会**免费自动打出** → 剧本里给它 <c>CostOverride = 0</c>，
///     否则按卡面 2 费规划会被误判成"打不起"。
///   · 每回合 2 费（涅奥祝福 −1：基础 3）。
///   · ★★ v0.2.1529（用户 2026-12-21）**恐惧模式改动**：「升级毒雾并把第七回合的蜃景替换为**触媒+**
///     （不再替换狩猎）」⇒
///       · 升级毒雾走 `BossDefs.Silent.DreadUpgradesByAct[1] = { NoxiousFumes }`；
///       · 第 6 回合的「狩猎 → 触媒」那条**删掉**（见下面 `Resolve`）。
/// </summary>
public static class SilentPoisonScript
{
    private const int TurnEnergy = 2;

    /// <summary>第二幕用的剧本（10 回合，之后 8～10 循环）。</summary>
    public static BossScript Build()
    {
        var turns = new List<BossTurn>
        {
            Turn("", 1,
                C<Envenom>(true), C<Backstab>(), C<Deflect>(),
                C<StrikeSilent>(burned: true), C<DefendSilent>()),

            // ⚠ 用户 2026-10-29 订正（最终口径）：
            //   「生存者（丢弃连续反弹）、连续反弹（奇巧）、防御（被烧）」——
            //   也就是**防御仍然由烘焙手套烧掉**（1~7 回合烧「打击×4、防御×3」的账不变），
            //   本回合真正发生的是：生存者打出（1 费）+ 连续反弹被丢弃后奇巧免费打出。
            //   修的是**选择器**：连续反弹原先漏了 `discardInstead: true`，而且烘焙手套的「消耗」
            //   发生在规划之前（名单为空 ⇒ 按「奇巧优先」把连续反弹烧掉了）。
            //   现在 `BossCardSelector.DeriveFromScript` 会在名单为空时按剧本就地补，
            //   于是手套烧的是剧本点名的防御，生存者弃的才是连续反弹。
            Turn("生存者（弃 1 张 → 连续反弹）、连续反弹（奇巧：被丢弃后免费打出）；防御被烧掉", 2,
                C<Survivor>(), C<Ricochet>(discardInstead: true, costOverride: 0),
                C<DefendSilent>(burned: true)),

            Turn("带毒刺击（6 伤 + 3 毒）、匕首雨（4 伤 ×2）；打击被烧掉", 3,
                C<PoisonedStab>(), C<DaggerSpray>(), C<StrikeSilent>(burned: true)),

            Turn("毒雾（每回合给玩家上毒）、尖啸；防御被烧掉", 4,
                C<NoxiousFumes>(), C<PiercingWail>(), C<DefendSilent>(burned: true)),

            Turn("", 5,
                C<StrikeSilent>(), C<EchoingSlash>(), C<StrikeSilent>(burned: true)),

            Turn("无尽刀刃（之后每回合 1 刀）、狩猎（10 伤，斩杀加成）；打击被烧掉", 6,
                C<InfiniteBlades>(), C<TheHunt>(), C<StrikeSilent>(burned: true)),

            // ★ v0.2.1529（用户 2026-12-21 削弱）：「第七回合的刀刃之舞改成蜃景」
            Turn("", 7,
                C<Shiv>(), C<Neutralize>(), C<Mirage>(), C<DefendSilent>(burned: true)),

            Turn("洗牌。", 8,
                C<Shiv>(burned: true), C<PoisonedStab>(), C<EchoingSlash>(), C<Deflect>()),

            Turn("小刀被烧掉；生存者、连续反弹（奇巧免费打出）、防御", 9,
                C<Shiv>(burned: true), C<Survivor>(), C<Ricochet>(discardInstead: true, costOverride: 0),
                C<DefendSilent>()),

            Turn("小刀被烧掉；匕首雨、中和+、防御", 10,
                C<Shiv>(burned: true), C<DaggerSpray>(), C<Neutralize>(true), C<DefendSilent>()),
        };

        return new BossScript
        {
            Turns = turns,
            LoopFrom = 8,     // 8～10 回合循环
            LoopLength = 3,
            // ★★ v0.2.1158：恐惧模式曾经是「第 6 回合的狩猎换成触媒」。
            // ★★ v0.2.1529（用户 2026-12-21）**改口径**：
            //   「恐惧模式改为升级毒雾并把**第七回合的蜃景替换为触媒+**（**不再替换狩猎**）」
            //   ⇒ 现在只覆盖第 7 回合：蜃景 → **触媒+**（`Accelerant` 升级版）；
            //     第 6 回合回到静态表（无尽刀刃 + 狩猎 + 打击被烧），恐惧模式不再动它。
            //   `DreadMode.IsActive` 只能**运行期**读（`BossDefs` 静态初始化那一刻恒为 false）⇒ 必须走 Resolve。
            //   能量账：第 7 回合 = 小刀 0 费 + 中和 0 费 + 触媒+ 1 费 ≤ 她的每回合 2 费。
            Resolve = turn =>
            {
                try
                {
                    if (turn != 7 || !Core.DreadMode.IsActive) return null;
                    return Turn("（恐惧模式：蜃景 → 触媒+，中毒额外触发）", 7,
                                C<Shiv>(), C<Neutralize>(), C<Accelerant>(true), C<DefendSilent>(burned: true));
                }
                catch { return null; }
            },
        };
    }

    /// <summary>第二幕的卡组（用户清单，23 张）。</summary>
    public static List<Type> Deck() => new()
    {
        typeof(Envenom), typeof(Backstab), typeof(InfiniteBlades), typeof(NoxiousFumes),
        typeof(DefendSilent), typeof(DefendSilent), typeof(DefendSilent),
        typeof(DefendSilent), typeof(DefendSilent),
        typeof(StrikeSilent), typeof(StrikeSilent), typeof(StrikeSilent), typeof(StrikeSilent),
        typeof(Survivor), typeof(Neutralize), typeof(Ricochet), typeof(DaggerSpray),
        typeof(EchoingSlash), typeof(Deflect), typeof(PoisonedStab), typeof(PiercingWail),
        typeof(Mirage), typeof(TheHunt),
    };

    /// <summary>
    /// 遗物（**4 个**）。涅奥的祝福由 <c>CarriesNeowBlessing</c> 自动带，这里写出来是为了顺序显示。
    /// ★ v0.2.1529（用户 2026-12-21）：**异蛇头骨（`SneckoSkull`）已从这里移除** ——
    ///   现在它是**进阶 9 的奖励**（`BossDefs.Silent.AscensionRelicsByAct`）。
    /// </summary>
    public static List<Type> Relics() => new()
    {
        typeof(RingOfTheSnake),   // 蛇之戒指
        typeof(NeowBlessing),     // 涅奥的祝福（已在身上时会被跳过，不会重复）
        typeof(ToastyMittens),    // 烘焙手套：每回合开始消耗手牌 1 张（"烧掉"）
        typeof(Anchor),           // 锚：战斗开始给格挡
    };

    private static BossTurn Turn(string note, int turnIndex, params ScriptCard[] cards)
        => new() { Note = string.IsNullOrWhiteSpace(note) ? string.Empty : $"{turnIndex}. {note}", Cards = new List<ScriptCard>(cards), Energy = TurnEnergy };

    private static ScriptCard C<T>(bool upgraded = false, bool burned = false, int costOverride = -1,
                                   bool discardInstead = false, string from = "deck")
        where T : MegaCrit.Sts2.Core.Models.CardModel
        => new()
        {
            Card = typeof(T), Upgraded = upgraded, From = from,
            Burned = burned, CostOverride = costOverride,
            // 奇巧牌：被上一张牌丢掉 → 免费自动打出（用户 2026-10-29：涂毒猎第 2 回合漏了这个标记，
            // 于是「生存者」按价值挑走了防御，连续反弹一直躺在手里）
            DiscardInstead = discardInstead,
        };
}
