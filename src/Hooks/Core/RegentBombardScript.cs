using System;
using System.Collections.Generic;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Cards;
using MegaCrit.Sts2.Core.Models.Potions;
using MegaCrit.Sts2.Core.Models.Relics;
using CharacterBosses.Relics;

namespace CharacterBosses.Core;

/// <summary>
/// 一层「**轰击储**」（储君 · 轰击 / 无色轴）—— 用户 2026-11-04 设计稿，
/// 设计原文与核对过程见 `docs/plans/boss-regent-bombard.md`。
///
/// 这是**一层**储君的**第二套设计**（第一套是「碎屑储君」`DebrisRegentScript`），
/// 与「铸剑/王储」「无色/辉星」同一套机制（按阵容/遭遇抽一边）。
///
/// 特殊效果「**环绕轨道**」（`Powers/BossOrbitalBombardPower.cs`）：
///   · 你以 1 层「光谱偏移」（`SpectrumShiftPower`）开始战斗 ⇒ 每回合多摸 1 张**随机无色牌**；
///   · 储君**第一回合被击晕**；第二回合打出「轰击」（`Bombardment`，18 伤、**消耗**）
///     之后它躺在**她的消耗牌堆**里，靠原版 `AfterAutoPrePlayPhaseEnteredEarly`
///     **每回合自动复燃一次**（这就是「环绕」）—— 这期间她一直处于被击晕状态、不出别的牌；
///   · 你**打出过无色牌的回合数**累加到 5 ⇒ 她「醒」过来，**并且轰击的伤害反过来打她自己**
///     （每次复燃 18 点自伤）。唤醒后是**两回合循环**。
///
/// ⚠ 唤醒的那一回合是**按剧本回合号**算的：唤醒发生在玩家第 5 个无色回合结束时，
///   而她的下一份计划是在**下一个玩家回合开始**时才规划的 ⇒ 所以「唤醒后第一回合」= 唤醒后的下一次规划。
///   具体实现见 `BossOrbitalBombardPower.WakeTurn`（记的是剧本回合号）。
/// </summary>
public static class RegentBombardScript
{
    public static BossScript Build()
    {
        // 唤醒后的两回合循环（用户原文）：
        //   A：星灭、隐秘藏品、金斧+（**保留，不出**）
        //   B：群星斗篷、拳斗、金斧+、防御（**没费**）
        //
        // 「不出 / 没费」用本项目一贯的写法表达：把它们列进 `Cards`，靠 `Energy` 让它们排到却打不出
        //（日志会打「跳过 [GOLD_AXE(费不够 1>0)]」，和辉星储第 2 回合的「究极防御没费不出」同一种表达）。
        //   · A 回合：星灭 1 费 + 隐秘藏品 0 费 ⇒ 只给 1 费，金斧+（1 费）打不出 ⇒ 正好「保留，不出」；
        //   · B 回合：群星斗篷 0 + 拳斗 1 + 金斧+ 1 = 2 费 ⇒ 给 2 费，防御（1 费）打不出 ⇒ 正好「没费」。
        var turnBombard = new BossTurn
        {
            Note = "2. 喝 2 瓶「马萨雷斯的赠礼」+ 轰击 + 笨拙×2（笨拙不可打出，只是她手里的填充）",
            Energy = 3,                       // 轰击 3 费
            // ★ 用户 2026-12-09：「第 2 回合喝下 2 瓶马萨雷斯的赠礼并打出 1 张轰击」。
            //   `MazalethsGift`（马萨雷斯的赠礼）反编译：`TargetType.AnyPlayer`、
            //   给目标 `RitualPower` 1 层（每回合结束 +1 力量）。她喝 ⇒ `BossPotions.ChooseTarget`
            //   的 `AnyPlayer` 分支返回**她自己** ⇒ 仪式落在她身上（力量会逐回合涨，轰击越来越疼）。
            Potions = Potions2(),
            Cards = Cards(C<Bombardment>(), C<Clumsy>(), C<Clumsy>()),
        };
        var wakeA = new BossTurn
        {
            Note = "唤醒后 A：星灭、隐秘藏品、金斧+（保留，不出）",
            // 星灭 1 费 + 隐秘藏品 **1 费** = 2 ⇒ 正好把 2 费花完，金斧+（1 费）打不出 = 用户要的「保留，不出」。
            // ⚠ 2026-11-05 修：这里原来写 Energy = 1（我以为隐秘藏品是 0 费），实测日志
            //   `跳过 [HIDDEN_CACHE(费不够 1>0)]` —— 隐秘藏品是 **1 费**，于是她只打了星灭。
            Energy = 2,
            Cards = Cards(C<DyingStar>(), C<HiddenCache>(), C<GoldAxe>(true)),
        };
        var wakeB = new BossTurn
        {
            Note = "唤醒后 B：群星斗篷、拳斗、金斧+、防御（没费）",
            Energy = 2,
            Cards = Cards(C<CloakOfStars>(), C<Fisticuffs>(), C<GoldAxe>(true), C<DefendRegent>()),
        };

        var script = new BossScript
        {
            // 只放静态回合表（给「没有 Resolve 也能工作」兜底：1 = 被击晕、2 = 轰击、3 = 唤醒 A、4 = 唤醒 B）
            // ★ 2026-11-26（用户：「轰击储的意图被你漏了一回合（x+1 回合）」）：
            //   原来这张表只到「唤醒后 A」⇒ 百科／意图表里**少了 B 那一回合**，看起来像只打一回合就停。
            //   现在把 wakeB 补成第 4 回合，并标 `LoopFrom=3 / LoopLength=2`（A、B 交替）——
            //   这份静态表只在 `Resolve` 取不到时才用（真实回合仍由下面那个 `Resolve` 决定），
            //   所以这么写只影响展示，不影响战斗。
            Turns = new List<BossTurn>
            {
                new() { Note = "1. 被击晕（环绕轨道）", Cards = new List<ScriptCard>(), Stunned = true },
                turnBombard,
                // ★ v0.2.1465（用户：「第二行是**击晕** → x+1 → x+2」）：唤醒前那一段「被击晕（等无色牌回合）」
                //   也补进静态表，这样第 2 行开头就是那一格击晕（否则第 2 行直接从唤醒 A 开始）。
                new() { Note = "被击晕（等无色牌回合）", Cards = new List<ScriptCard>(), Stunned = true },
                wakeA,
                wakeB,
            },
            LoopFrom = 4,
            LoopLength = 2,
            // ★★ v0.2.1457（用户 2026-12-19：「轰击储：写法参考仪式兽，**分为 2 行**」）：
            //   第 1 行「击晕 → 轰击 →（箭头指回轰击自己）」；第 2 行「击晕 → x+1 → x+2 →（箭头指回 x+1）」。
            //   恐惧模式第 1 回合就打轰击（没有开场击晕）⇒ 第 1 行只有轰击自己（自环）。
            GraphRows = new[] { (1, 2, 2), (3, 5, 4) },
            GraphRowsDread = new[] { (1, 2, 2), (3, 5, 4) },
            // ★ 2026-11-26（用户：「把那两个回合改成 x+1 和 x+2，能力面板不动」）：
            //   能力面板里的记法是「x = 最后一次被击晕的回合」，所以循环第一回合（唤醒 A）= **x+1**、
            //   唤醒 B = x+2。这个字段只影响百科的回合列，不影响战斗。
            LoopLabelOffset = 1,
            // ★ 真正的回合选择走这里：被击晕的回合数由玩家决定 ⇒ 长度不固定。
            //   2026-11-13（恐惧模式，用户当轮口径）：「轰击储**第一回合就打轰击**，而不是第二回合」
            //   ⇒ 恐惧模式下打轰击的那一回合是第 1 回合，之后立刻进入被击晕状态。
            //   （`DreadMode.IsActive` 在这里是**运行期**求值 —— `Resolve` 每次取回合表时才跑，
            //     不像 `Build()` 那样在 `BossDefs` 静态初始化时就定死。）
            Resolve = turn =>
            {
                bool dread = Core.DreadMode.IsActive;
                int bombardTurn = dread ? 1 : 2;

                BossTurn picked;
                string which;
                if (turn < bombardTurn)
                {
                    picked = new BossTurn
                    {
                        Note = dread ? "1.（恐惧）先打轰击 —— 见下一回合" : "1. 被击晕（环绕轨道）",
                        Cards = new List<ScriptCard>(),
                        Stunned = true,
                    };
                    which = "被击晕（开场）";
                }
                else if (turn == bombardTurn)
                {
                    picked = turnBombard;
                    which = "打轰击那一回合";
                }
                else if (!Powers.BossOrbitalBombardPower.Awake)
                {
                    // ★★ v0.2.1192（用户实测：「轰击打出一次后就不再打了」）：
                    //   走到这里 = 轰击已经打出去了、她在等仪式兽的「野兽咆哮」把她打醒。
                    //   斗兽场里那只仪式兽不一定喊得出来（它的招会被重复执行/被犁卡住），
                    //   一旦喊不出来她就整场不出牌 ⇒ 这里查一条**竞技场兜底**：
                    //   空过 3 个回合还没醒就强制唤醒一次（函数内部自带「只在竞技场」的判断）。
                    Powers.BossOrbitalBombardPower.ArenaWakeFallbackIfStalled(turn, bombardTurn);
                    picked = new BossTurn
                    {
                        Note = "被击晕（轰击在她的消耗牌堆里，每回合自动复燃）",
                        Cards = new List<ScriptCard>(),
                        Stunned = true,
                    };
                    which = "被击晕（等无色牌回合）";
                }
                else
                {
                    int k = turn - Powers.BossOrbitalBombardPower.WakeTurn;
                    // ★★ v0.2.1162（#2「轰击储 vs 仪式兽」）：被「野兽咆哮」的昏鸣打晕的那一回合
                    //   （= 强制唤醒的那一回合，turn < WakeTurn）**一张牌都不出** ——
                    //   用户原话：「因为野兽咆哮获得昏鸣的那一个回合因为轰击占用了唯一的出牌机会，
                    //   所以当回合其它牌都不出」。轰击本身已经由原版复燃机制打出去了（而且改打她自己）。
                    if (k < 0)
                    {
                        picked = new BossTurn
                        {
                            Note = "被「野兽咆哮」的昏鸣击晕 ⇒ 这一回合只有复燃的轰击（打她自己）",
                            Cards = new List<ScriptCard>(),
                        };
                        which = "被昏鸣击晕（轰击已改打她自己）";
                    }
                    else
                    {
                        picked = (k % 2 == 0) ? wakeA : wakeB;
                        which = (k % 2 == 0) ? "唤醒后 A" : "唤醒后 B";
                    }
                }

                // ★ v0.2.1106（玩家 2026-12-06 联机反馈「轰击储醒来时稳定触发」）：
                //   醒来之后她走 `k % 2` 的 A/B 循环，而 `k = turn − WakeTurn` —— **WakeTurn 差 1
                //   就会让 A/B 互换**（一端打 A、另一端打 B ⇒ 整场彻底分叉）。
                //   这一行两端逐字可比：turn / WakeTurn / k / 选了哪套 / Awake / ColorlessTurns。
                //   只在她回合号变化时打一次（每回合一行）。
                NoteResolved(turn, which, dread, bombardTurn);
                return picked;
            },
        };
        return script;
    }

    /// <summary>卡组（剧本里出现过的牌；剧本手牌另外自己造，卡组只影响「牌堆里数得到」的那些判定）。</summary>
    public static List<Type> Deck() => new()
    {
        typeof(Bombardment),                    // 轰击
        typeof(DyingStar), typeof(DyingStar),   // 星灭
        typeof(HiddenCache), typeof(HiddenCache),   // 隐秘藏品
        typeof(GoldAxe), typeof(GoldAxe),       // 金斧
        typeof(CloakOfStars),                   // 群星斗篷
        typeof(Fisticuffs), typeof(Fisticuffs), // 拳斗
        typeof(Clumsy), typeof(Clumsy),         // 笨拙（诅咒）
        typeof(DefendRegent), typeof(DefendRegent), typeof(DefendRegent),
    };

    /// <summary>遗物（用户清单）：天赋君权 / 涅奥的祝福 / 红面具 / 烛台。</summary>
    /// <summary>
    /// 轰击储的遗物。★ v0.2.939（用户 2026-11-25）：
    /// > 「恐惧模式下轰击储获得灯笼，其它不变」
    /// ⇒ 普通模式原样；恐惧模式**多一件「灯笼」**（第 1 回合 +1 能量）。
    /// 走 `RelicsFactory`（运行期求值）才能读到 `DreadMode.IsActive` —— 静态初始化那一刻恒为 false。
    /// ★ v0.2.1156（用户 2026-12-09）：「增强轰击储，**他全难度**获得药水腰带（使他有 2 个药水栏位）」
    /// ⇒ `PotionBelt`（药水腰带）进**普通清单**，恐惧模式同样带着（躲不掉）。
    /// 栏位数本身由 `BossDefs` 那套设计的 `PotionSlots = 2` 兑现（影子玩家的遗物钩子不跑，
    /// 不能只靠腰带自己的 `AfterObtained`）。
    /// </summary>
    public static List<Type> Relics()
    {
        var relics = RelicsNormal();
        if (Core.DreadMode.IsActive) relics.Add(typeof(Lantern));   // 灯笼：第一回合 +1 能量
        return relics;
    }

    private static List<Type> RelicsNormal()
    {
        var relics = new List<Type>
        {
            typeof(DivineRight),         // 天赋君权（起始）：战斗开始获得辉星
            typeof(NeowBlessing),        // 涅奥的祝福（第 2 件，所有 Boss 都一样）
            // 红面具（战斗开始给对手 1 层虚弱）—— ★ v0.2.1196 用户 2026-12-10：「削弱轰击储，全难度移除红面具」
            typeof(Chandelier),          // 烛台：第 3 回合开始 +3 能量
            typeof(PotionBelt),          // 药水腰带：2 个药水栏位（用户 2026-12-09，全难度）
            // ★ v0.2.1368（用户 2026-12-17）：「移除他的奥利哈刚」⇒ 这一行删掉
        };

        // ★ v0.2.1368（用户 2026-12-17）：「让轰击储获得『强壮的瓦皮』遗物，战斗开始时他有一只 60 血瓦皮
        //   （带瓦皮的忠诚 + 无瑕）帮他扛伤」。`WuppyStrong` 是原版 0.113 才有的遗物，
        //   0.111 的编译引用里没有这个类型 ⇒ 运行期按名字找（找不到就只记一行日志）。
        // ⚠⚠ v0.2.1372（用户 2026-12-17）：暂时**不给他挂瓦皮遗物**——
        //   挂上之后「用攻击牌打储君他们俩都不掉血」（瓦皮的忠诚把伤害吸走了，
        //   但它自己又没有正常掉血 ⇒ Boss 变成打不死）。先撤回这一步，
        //   等“敌方侧宠物血条 + 吸伤流程”搞定了再加回来。
        var wuppy = ResolveRelicType("WuppyStrong") ?? ResolveRelicType("Wuppy");   // 0.115 只有 Wuppy
        if (wuppy != null) relics.Add(wuppy);
        else Logger.Log("[CharBoss] 轰击储：找不到遗物 WuppyStrong（强壮的瓦皮）⇒ 这一版先不给他挂（版本不支持？）");

        return relics;
    }

    /// <summary>按简单类名在已加载程序集里找原版遗物类型（跨版本安全，找不到返回 null）。</summary>
    private static Type? ResolveRelicType(string simpleName)
    {
        try
        {
            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                try
                {
                    var t = asm.GetType("MegaCrit.Sts2.Core.Models.Relics." + simpleName, throwOnError: false);
                    if (t != null) return t;
                }
                catch { /* 忽略 */ }
            }
        }
        catch { /* 忽略 */ }
        return null;
    }

    /// <summary>
    /// 开场带着的药水（用户 2026-12-09：「战斗开始时带有 2 瓶马萨雷斯的赠礼」）。
    /// 由 `CharBossMonster.EnsurePotionsOnce` 在开战第一次准备回合时按
    /// `BossDefinition.PotionsForAct` / `PotionSlotsForAct` 发放，栏位数在
    /// `BossDefs` 的这套设计里写死 2，所以正好两瓶、正好两格。
    /// </summary>
    public static List<Type> InitialPotions() => new()
    {
        typeof(MazalethsGift),
        typeof(MazalethsGift),
    };

    /// <summary>剧本里「这一回合先喝 2 瓶马萨雷斯的赠礼」。</summary>
    private static List<ScriptPotion> Potions2() => new()
    {
        new ScriptPotion { Potion = typeof(MazalethsGift), Note = "马萨雷斯的赠礼 #1（仪式 +1）" },
        new ScriptPotion { Potion = typeof(MazalethsGift), Note = "马萨雷斯的赠礼 #2（仪式 +1）" },
    };

    // ── 小工具（与其它剧本一致） ──────────────────────────────

    private static List<ScriptCard> Cards(params ScriptCard[] cards) => new(cards);

    private static ScriptCard C<T>(bool upgraded = false) where T : CardModel
        => new() { Card = typeof(T), Upgraded = upgraded, From = "deck" };

    /// <summary>上一次打日志的「她的回合号」+「选了哪套」（只在换回合/换套时打一行）。</summary>
    private static int _loggedTurn = -1;
    private static string _loggedWhich = "";

    private static void NoteResolved(int turn, string which, bool dread, int bombardTurn)
    {
        try
        {
            // ★ v0.2.1157：以前只比回合号 ⇒ `Resolve` 在**同一帧**会被问好几次
            //   （展示用 + 规划用，回合号一个是 1 一个是 2）⇒ 日志里刷出几十行「回合=1/回合=2」。
            //   现在连「选了哪套」一起比，同一组合只打一次。
            if (turn == _loggedTurn && string.Equals(which, _loggedWhich, StringComparison.Ordinal)) return;
            _loggedTurn = turn;
            _loggedWhich = which;
            int wakeTurn = Powers.BossOrbitalBombardPower.WakeTurn;
            bool awake = Powers.BossOrbitalBombardPower.Awake;
            int k = turn - wakeTurn;
            string parity = (k % 2 == 0) ? "偶→A" : "奇→B";
            string key = awake ? $"k={k}({parity})" : "k=-";
            Logger.Log($"[CharBoss] 环绕轨道·剧本选择：她的回合={turn} 打轰击回合={bombardTurn} 恐惧={dread} | " +
                       $"WakeTurn={wakeTurn} 已唤醒={awake} ColorlessTurns={Powers.BossOrbitalBombardPower.ColorlessTurns} " +
                       $"{key} ⇒ {which}");
        }
        catch { /* 纯诊断 */ }
    }
}
