using System;
using System.Collections.Generic;
using System.Linq;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;
using CharacterBosses.Monsters;

namespace CharacterBosses.Core;

/// <summary>
/// 华丽猎的**出牌 AI**（2026-12-03 重做；设计稿见 `docs/plans/silent-grand-finale-rework.md`）。
///
/// 她现在是真牌堆 Boss（真抽牌堆 / 手牌 / 弃牌堆），所以每回合要在**玩家回合开始那一刻**
/// 决定「这一手打哪几张、按什么顺序打」。规则按用户口径写成确定性贪心（不做搜索）：
///
///   ① **第 1 回合**：必打「速行者+」，再打「背刺」；
///   ② 抽牌堆为空 + 手里有[华丽收场] ⇒ 立刻打（决胜）；
///   ③′ ★ v0.2.1237（用户口径）：抽牌堆 **1~6** 张 + 手里有华丽收场 ⇒ **先把凑华丽排出来**
///      （打抽牌牌把堆抽到 0 → 立刻接华丽收场），**再**走 ① —— 否则第 1 回合的 2 费全被速行者+ 吃掉，
///      1 费的杂技 / 后空翻根本排不进去（实机日志「凑华丽凑不出来 …… 能量 0」就是这个）。
///      ★ v0.2.1238：窗口曾扩到 **1~8**，并且加了三条硬规则（见 ③′ 那段注释里的算术）：
///        · 只接受「抽得**正好**等于抽牌堆张数」的组合（多抽一张会触发洗牌 ⇒ 堆不为 0 ⇒ 反而打不出）；
///        · 凑不出时**真的给抽牌牌打上「保留」**留到下回合再凑（不能再出现「说留着、回合结束又丢光」）；
///        · 日志把「为什么凑不出 / 最多只能抽几张 / 下回合能不能凑」写成可读的算术。
///      ★★★ **v0.2.1249（用户 2026-12-14：「怎么抽牌堆剩 7 张也开始凑了，我希望只有剩 0~6 张的时候
///        能打出华丽，不然有点太强了」）⇒ 窗口收回到 1~6**（`FinaleWindowMax = 6`，
///        见 ③′ 里那个常量）。抽牌堆 7 张及以上 ⇒ ②（堆空）与 ③′（≤6）**两个入口都不成立**
///        ⇒ 她这一手**不会**把华丽收场排进计划、意图里也不会出现它。
///   ③ **凑华丽**：手里有华丽收场、抽牌堆还剩几张时，先按「抽得多」的顺序打抽牌牌
///      （杂技 3 → 后空翻 2 → 逃脱计划/早有准备 1），只要这样能把抽牌堆抽到 0、
///      并且**之后还有能量**打华丽收场，就这么打；凑不出来时这些牌一张都不打（留着）；
///   ④ 剩下的能量按「价值序」贪心出牌（减益 → 攻防 → 其余）；
///   ⑤ 华丽收场没打出去 ⇒ 进手那一刻就打上「保留」，回合结束留在手里。
///
/// ⚠ 第一版刻意简单：先让用户看手感，再按反馈迭代（下一步大概率要加「多步搜索」与「抽到的新牌」）。
/// </summary>
public static class GrandFinaleSilentBrain
{
    /// <summary>华丽收场的 entry。</summary>
    private const string GrandFinale = "GRAND_FINALE";

    /// <summary>
    /// ★★★ v0.2.1249（用户：「怎么抽牌堆剩 7 张也开始凑了，我希望只有剩 0~6 张的时候能打出华丽」）
    /// —— **凑华丽的窗口上限 = 6**（② 「抽牌堆为空 ⇒ 立刻打」那一条是 0，不在这里）。
    /// 唯一权威：`Plan` 的 ③′ 闸门与 `FindGrandFinaleInDrawPile` 都用它。
    /// ⚠ **不许放宽**（放宽 = 直接把「太强」放回来）。
    /// </summary>
    internal const int FinaleWindowMax = 6;

    /// <summary>这一场是不是华丽猎（走本 AI）。</summary>
    public static bool Matches(CharBossMonster? boss) => GrandFinaleSilentScript.IsGrandFinale(boss);

    /// <summary>
    /// 常规出牌的**价值序**（越靠前越先打）。只影响「怎么花剩下的能量」，
    /// 不影响丢弃优先级（那张表在 <see cref="GrandFinaleSilentScript.DiscardPriority"/>）。
    /// </summary>
    private static readonly string[] PlayOrder =
    {
        "NEUTRALIZE",      // 中和：0 费、伤害 + 虚弱，永远先打
        "BACKSTAB",        // 背刺：0 费消耗
        // ★ 2026-12-03（用户：「提高谋杀的出手优先级」）：谋杀从「投掷匕首之后」提到这里 ——
        //   它是她最值钱的一发（伤害 = 1 + 她本场所有抽牌），排在价值序前面才不会被能量挤掉。
        "MURDER",          // 谋杀（★ v0.2.1246：**默认未升级 = 3 费**；进阶 9 才升级成 2 费的谋杀+）
        "SUCKER_PUNCH",    // 突然一拳：伤害 + 虚弱
        "LEG_SWEEP",       // 扫腿：虚弱 + 大量格挡
        "DAGGER_THROW",    // 投掷匕首：伤害 + 抽 1
        "RICOCHET",        // 连续反弹
        "FLICK_FLACK",     // 翻越撑击：群攻
        "UNTOUCHABLE",     // 触不可及：大格挡
        // ★★★ v0.2.1257：`"SURVIVOR"`（生存者：格挡 + 弃 1）**从这张表和卡组里一起去掉**
        //   —— 用户：「这个生存者很烦人，把它换成防御吧」。卡组下标 3 现在是 `DEFEND_SILENT`
        //   （已经在下面第 13 位，所以这里不需要再补一行）。
        "BLUR",            // 残影：格挡且下回合不清
        "DEFLECT",         // 偏折：0 费格挡
        "STRIKE_SILENT",   // 打击
        "DEFEND_SILENT",   // 防御
        // 抽牌牌（ACROBATICS / PREPARED / BACKFLIP / ESCAPE_PLAN）不在这张表里：
        // 它们只由「凑华丽」（③）与 ④′ 决定打不打，见 TryPlanGrandFinaleDraws。
    };

    /// <summary>这张牌打出去会抽几张（「凑华丽」用）。</summary>
    private static int DrawsOf(string entry)
    {
        switch (entry)
        {
            case "ACROBATICS": return 3;
            // ★ v0.2.1291：箭雨 `SALVO` **不抽牌**（净 0）⇒ 不进这张表（它只负责「本回合保留手牌」）
            case "BACKFLIP": return 2;
            // ★★★ v0.2.1295：**独门技术**（1 费：抽 2 + 本回合保留你的手牌）⇒ 净 2。
            //   它是 v0.2.1295「不打保留也 100%」那条路的零件：尾段下标 19（原防御）。
            //   ⚠ 反编译 `Models/Cards/Expertise.cs`：STS2 的独门技术是 `CardsVar(2)`（升级 +1）⇒ 抽 2。
            case "EXPERTISE": return 2;
            case "ESCAPE_PLAN": return 1;
            case "PREPARED": return 1;
            case "DAGGER_THROW": return 1;
            default: return 0;
        }
    }

    /// <summary>
    /// 这张牌打出去以后**她的抽牌堆净减少几张** —— 「凑华丽」的算术**必须**用这个数，不是 <see cref="DrawsOf"/>。
    ///
    /// ★★ v0.2.1239（用户 2026-12-14：「如图，**第一回合 4~6 还是不行。为什么？**」）：
    ///   翻 `CharBossMonster.PlayOne`（2451~2468 行）才发现「逃脱计划 `ESCAPE_PLAN`」**根本不会让抽牌堆变少** ——
    ///   她打它之前，代码会先往抽牌堆**顶上塞一张「防御」**（用户 2026-11-08 的口径
    ///   「令逃脱计划一定会抽到技能牌，每次她打出它都会获得对应格挡」），然后它抽的那 1 张
    ///   就是这个刚塞进去的「防御」⇒ 抽牌堆 **−1 +1 = 0**（实机日志实证那行
    ///   `[CharBoss] 逃脱计划：已把一张「防御」放到抽牌堆顶（必定抽到技能牌）`）。
    ///   而 v0.2.1238 的算术表把它当成「抽 1」⇒ 「杂技3 + 逃脱计划1 = 4 张」这类组合被算成能凑上，
    ///   实际打完抽牌堆还是 4 张 ⇒ 华丽收场照样打不出来。这正是用户看到的
    ///   「**意图里出现了华丽收场，但实际没用出来**」的其中一个来源（计划把净抽数算多了）。
    ///   ⚠ 这里只影响**规划期算术**；`DrawsOf` 仍用于「会抽到哪几张」的预览（它确实会抽到那张防御）。
    ///
    /// ★★★ v0.2.1280（用户 2026-12-15：「？**逃脱计划是抽 1 啊**」）：
    ///   上面那条「塞防御 ⇒ 净 0」的补丁**已删**（见 `CharBossMonster.PlayOne` 里那段注释）⇒
    ///   逃脱计划回到卡面语义：**抽 1 张牌 = 净 −1**。所以这里不再特判 0。
    ///   实测收益（`.tmp\sly-v1280-escape.out.txt`，rows 口径 A，200 节奏 × 14 回合 × 2 种子）：
    ///   **不保留时覆盖率 87.7% → 98.9%**（270/273），P=1 也从此有第三张「净 1」可用。
    /// </summary>
    private static int PileReduction(string entry)
        => DrawsOf(entry);   // ★★★ v0.2.1280：逃脱计划改回「按卡面抽 1」⇒ 净 1（不再特判 0）

    /// <summary>
    /// **抽牌牌**的常规出牌顺序（用户 2026-12-03：「抽上来的逃脱计划为什么不出？」）。
    /// 它们平时照常打 —— 只有「凑华丽」判定要留着（抽牌堆快见底 + 手里有华丽收场）时才整组跳过。
    /// 排序：抽得多的先（杂技 3 → 后空翻 2），0 费的紧跟（逃脱计划 / 早有准备）。
    /// </summary>
    private static readonly string[] DrawCardOrder =
    {
        "ACROBATICS",   // 杂技：1 费抽 3 弃 1（净减 3）
        "BACKFLIP",     // 后空翻：1 费 5 格挡 + 抽 2（净减 2）
        // ★ v0.2.1295：独门技术（1 费抽 2 = 净减 2）—— 与 v0.2.1289 同一个位置（后空翻之后）。
        //   窗口外照常打（当燃料），窗口内由 `protectDrawCards` / 凑华丽判定接管。
        "EXPERTISE",
        // ★ v0.2.1291：箭雨 `SALVO` 不放这里 —— 它净抽 0（不是抽牌牌），由下面那条专门的规则打
        "ESCAPE_PLAN",  // 逃脱计划：0 费抽 1（★ v0.2.1280：按卡面 = **净减 1**；不再塞防御）
        "PREPARED",     // 早有准备：0 费抽 1 弃 1（净减 1）
    };

    /// <summary>
    /// ★★★ v0.2.1243：这五张是「**能净减少抽牌堆**的牌」= 凑华丽收场的零件。
    ///   抽牌堆 ≤ <see cref="GrandFinaleSilentScript.DrawCardProtectPileMax"/>（16）张时，
    ///   它们**一张都不许当燃料烧**（除非这一手正好能用它们把堆抽到 0）。
    ///
    /// 为什么需要这个判据（实机 mod_log 12:13:55 逐行对账，见报告）：
    ///   ④ 的「价值序」表里**有投掷匕首**（`PlayOrder` 第 6 位，1 费 9 伤 + 抽 1），
    ///   而 ④′ 对四张抽牌牌的「留手」闸门（`holdDraws`）**管不到它** ——
    ///   于是那一回合她一边在日志里写「本回合杂技/早有准备/后空翻/逃脱计划一律不打」，
    ///   一边用价值序把**投掷匕首**打出去当伤害牌：抽牌堆 3 → 2，
    ///   而投掷匕首正是 P=3/2/1 唯一能凑的那张 ⇒ 这一手永远凑不齐了。
    ///   ⇒ 窗口内把「价值序里的抽牌牌」也一并跳过。
    /// </summary>
    private static bool IsDrawCardEntry(string entry)
        => entry == "ACROBATICS" || entry == "BACKFLIP" || entry == "PREPARED"
        || entry == "DAGGER_THROW" || entry == "ESCAPE_PLAN"
        || entry == "EXPERTISE";   // ★ v0.2.1295：独门技术（净 2）；v0.2.1291 起的箭雨不是抽牌牌（净 0）

    private static int _fuelSkipLogs;

    /// <summary>
    /// 「抽牌堆见底 + 手里有华丽收场」⇒ 抽牌牌一律不当燃料（除非这一手正好能用它们把堆抽到 0）。
    ///
    /// ★ v0.2.1243：区间从 `FinaleWindowMax`(8) 换成
    /// <see cref="GrandFinaleSilentScript.DrawCardProtectPileMax"/>（**16**）——
    /// 模拟实证 8 → 91.7%、16 → 99.8%（`.tmp\sly-grandfinale-feasibility.py` 表 12）。
    /// 原因：8 只盖住「这一手」，可抽牌牌在**更早**（抽牌堆还没见底时）就被烧掉的话，
    /// 等抽牌堆磨到 6 张时它们已经躺在弃牌堆里了，手里和堆底都只剩垃圾 —— 算术上必败。
    /// 必须在**凑华丽已经判完**之后看：
    ///   · 凑成功（`finalePlayed`）⇒ 抽牌堆此刻已是 0，保护没有意义，交还给原逻辑；
    ///   · 凑不出 ⇒ 这些牌是她这一手/下回合唯一的解，**必须留手**。
    /// 纯读同步状态（手牌 / 抽牌堆张数 / 写死的区间）⇒ 联机确定性不变。
    /// </summary>
    private static bool ProtectDrawCards(CardModel? finale, bool finalePlayed, int drawLeftBefore, int windowMax)
        => finale != null && !finalePlayed && drawLeftBefore > 0 && drawLeftBefore <= windowMax;

    /// <summary>
    /// 算这一回合的计划。
    /// <paramref name="pcs"/> 是她的影子玩家状态（手牌/抽牌堆/弃牌堆/能量都是真的）。
    /// </summary>
    public static List<PlannedPlay> Plan(CharBossMonster boss, PlayerCombatState pcs, BossDefinition def)
    {
        var result = new List<PlannedPlay>();
        int energy = Math.Max(0, pcs.Energy);
        int drawLeft = pcs.DrawPile.Cards.Count;
        int drawLeftBefore = drawLeft;      // ★ v0.2.1239：收尾复核华丽收场是否真的合法要用
        var hand = pcs.Hand.Cards.Where(c => c != null).ToList();
        var used = new HashSet<CardModel>();

        // 每次规划都从零重算「虚意图」（`Finish` 里重填）；放在这里先清一次，
        // 万一这次规划提前抛异常，面板上也不会挂着上一手的旧虚意图。
        try { boss.HollowPlays.Clear(); } catch { /* 纯显示 */ }

        Logger.Log($"[CharBoss] 华丽猎 AI：回合 {boss.TurnNumber} 手牌 {hand.Count} 张 " +
                   $"[{string.Join(",", hand.Select(Entry))}] 能量 {energy} 抽牌堆 {drawLeft} 弃牌堆 {pcs.DiscardPile.Cards.Count}");

        // ── 华丽收场：保留关键字（没打出去就留在手里） ──
        var finale = FindInHand(hand, GrandFinale);
        if (finale != null) EnsureRetain(finale);
        // ── ★★★ v0.2.1295（用户 2026-12-15：「用无保留①独门技术吧，感觉她的抽牌卡多样一些观感会更好」）：
        //   **v0.2.1292/1293/1294 那五条「给抽牌卡打保留」已整段删除** —— 不再给杂技 / 后空翻 /
        //   投掷匕首 / 早有准备 / 逃脱计划打「保留」（牌组里也没有「特殊效果：她所有抽牌卡获得保留」
        //   那一条了，16 语言文案一并撤回）。手牌回到「华丽收场 + 每回合抽 3 张」。
        //   100% 改由**尾段那一格**给：`DrawOrder()` 下标 19 的「防御」→ **独门技术**（净 2 / 1 费），
        //   把老失败的那 17 例（P=6、手里只有杂技3、堆里只有匕首1+早准1 ⇒ 3+1+1=5）填成 3+2+1=6。
        //   实测（rows 口径，200 节奏 × 14 回合 × 2 种子，`.tmp\sly-v1308-final.out.txt` /
        //   `.tmp\sly-v1314-order.out.txt`）：**1773/1773 = 100.00%**（失败 0）；
        //   大样本 10 种子 × 500 节奏 22505/22505 = 100.00%；落地/场 4.43（「五张保留」那版是 5.25）。
        //   ⚠ 反过来说明为什么以前没做到：v0.2.1276–1291 那批「加牌/换尾段没用」的测量里，
        //     模拟器从没改过 `gf.DECK`（要加的牌根本没进抽牌堆）⇒ 那些结论已作废。

        // ── ★★★ v0.2.1277 曾在这里给「四张净抽牌零件」全部打上「保留」（Retain）⇒ 覆盖率 100.0%
        //   （`.tmp\sly-v1277-retain.out.txt` R4：保留 + 四张全 0 档 = 2050/2050）。
        //   ★★★ v0.2.1279（用户 2026-12-15：「**手牌常驻 5 张不是我希望的，我还是希望她每回合抽 3**
        //   （如果华丽在手加上华丽就是 4 张牌）」）⇒ **这一段已撤掉**：她回到「华丽收场 + 每回合抽 3 张」。
        //   代价用数字说清（`.tmp\sly-v1278-menus.out.txt`，rows 口径 A，200 条节奏 × 14 回合 × 2 种子）：
        //     · 四张全保留（v0.2.1277）……………………… **100.0%**
        //     · 只保留「杂技+后空翻」…………………… 89.6%（手牌常驻 3 张）
        //     · 只保留两张净 1（早有准备+投掷匕首）…… 87.7%（= 不保留的数，手牌更挤 ⇒ 不划算）
        //     · 只保留「早有准备」/「投掷匕首」………… 83.8% / 83.0%
        //     · **完全不保留（本版）………………… 87.7%**（v0.2.1276 那一版，手牌 = 华丽收场 + 3 张）
        //     · 不保留 + 四张全 0 档 ………………… 79.3%（反而更差 ⇒ 四张全 0 档跟着一起撤）
        //     · 不保留 + 加牌（各多 1 张零件 / 尾段 7 格全零件）… 86.9% / 85.5% / 85.2% ⇒ **加牌也没用**
        //   ⇒ **「不常驻保留」与「100% 保证」两者不可兼得**（唯一到 100% 的路就是让四张零件不进弃牌堆）。
        //   ⚠ 仍然成立的一条硬事实：**P=1 只能靠「净 1」**（早有准备 / 投掷匕首）——
        //     杂技 3 / 后空翻 2 / 逃脱计划 0 的任意组合都凑不出 1，所以这两张不能删。

        // ★★★ v0.2.1255（图 5：「剩 6 张、手里有杂技却不凑」）：**华丽收场还在抽牌堆里**时，
        //   ③′ 的「手里有华丽收场」这个前提不成立 ⇒ 整段凑华丽被跳过（实机 mod_log 20:08:08
        //   `回合 3 手牌 4 张 [ACROBATICS,NEUTRALIZE,MURDER,DAGGER_THROW] 能量 3 抽牌堆 6`
        //   后面**没有任何** `凑华丽` 行 —— 那一刻 `GRAND_FINALE` 还在抽牌堆第 2 位，
        //   直到 20:09:19 被「本能反应」抽上来才凑成）。可「把 6 张**正好**抽到 0」这件事本身
        //   **必然**包含抽到那张华丽收场（它就在这 6 张里）⇒ 判据只要把
        //   「华丽收场在**抽牌堆**里」也算进窗口即可，算术与硬条件一个字都不改。
        //   只在 `drawLeft ≤ FinaleWindowMax`（0~6）时才往下走 ⇒ 窗口没有被放宽。
        var finaleInPile = finale == null ? FindGrandFinaleInDrawPile(pcs, drawLeft) : null;

        int finaleCost = finale == null ? 0 : CostOf(finale);

        // ── ② 抽牌堆已经空了 + 手里有华丽收场 ⇒ 立刻打（**最高优先级**） ──
        //
        // ★★ v0.2.1068（用户：「华丽是 0 费，谋杀+ 是 2 费，有的时候他俩都可以出（她抽牌堆恰好为空），
        //   但是不会一起出，这又是为什么？」+「华丽的出手优先级应该是最高的，高于谋杀」）：
        //   根因是这里原来**早返回** —— 把华丽收场加进计划就 `return Finish(...)`，剩下的能量
        //   既不补谋杀、也不补防御/格挡 ⇒ 抽牌堆恰好为空且手里有谋杀时，她只打华丽收场一张，
        //   2 点能量白白留着。现在只记一个 `finalePlayed`，**继续往下走**价值序（谋杀排第 3 位），
        //   于是「华丽收场 → 谋杀」会在同一手里一起打出来。
        bool finalePlayed = false;
        if (finale != null && drawLeft == 0 && finaleCost <= energy)
        {
            if (TryAdd(boss, finale, ref energy, result, used, "抽牌堆为空 ⇒ 华丽收场"))
                finalePlayed = true;
        }

        // ── ① 第 1 回合固定顺序：**速行者+ → 背刺 →（若窗口开）凑华丽 → 其余** ──────────
        //
        // ★★★ v0.2.1244（用户 2026-12-14，逐字）：「另外**第一回合应该一定让速行者和刺杀最先出**」。
        //
        //   v0.2.1237~1243 的形状是「③′ 华丽窗口**先于** ①」—— 理由是「第 1 回合能量被速行者+
        //   吃干了，1 费的杂技排不进去」。可那样一来**玩家看到的第一手是「杂技 → 华丽收场 →
        //   速行者 → 背刺」**（实机 mod_log 12:36:39 / 12:37:27 / 12:37:36 / 12:37:39 / 12:38:15
        //   每一版计划都是 `[ACROBATICS, SPEEDSTER, BACKSTAB, DAGGER_THROW]`），
        //   与用户点名的「速行者和刺杀最先出」相反。
        //
        //   现在把 ① 提到 ③′ **之前**（只在第 1 回合）：
        //     · 第 1 回合能量 **7**（烫嘴可可 +4、带刺手甲 +1）⇒ 速行者+ 3 费 + 背刺 0 费 = **3 费**，
        //       还剩 **4 费**给凑华丽（杂技 1 + 后空翻 1 + 早有准备 0 最多 2~3 费）⇒ **装得下**；
        //     · 第 2 回合起 `TurnNumber > 1` ⇒ 这个块整段不执行，③′ 仍排在最前（现状不变）。
        //   ⚠ 能量不够时 `TryAdd` 自己会失败并打日志，绝不硬出。
        bool turn1 = false;
        try { turn1 = boss.TurnNumber <= 1; } catch { turn1 = false; }
        if (turn1)
        {
            Logger.Log("[CharBoss] 华丽猎：第 1 回合固定顺序：速行者 → 背刺 → （若窗口开）凑华丽 → 其余"
                       + "（用户 2026-12-14 口径：这三手最先出；凑华丽排在它们之后）");
            foreach (var entry in new[] { "SPEEDSTER", "BACKSTAB" })
            {
                var fixedCard = FindInHand(hand, entry);
                if (fixedCard == null || used.Contains(fixedCard)) continue;
                if (!TryAdd(boss, fixedCard, ref energy, result, used, "第 1 回合固定出牌（最先出）")) continue;
                Logger.Log($"[CharBoss] 华丽猎：第 1 回合固定顺序 ⇒ 先打「{TitleOf(fixedCard)}」"
                           + $"（剩 {energy} 费；凑华丽要用剩下的能量排）");
            }
        }

        // ── ③′ 华丽窗口（★ v0.2.1249：抽牌堆 **1~6**，见下面 `FinaleWindowMax`）：把「抽空 ⇒ 华丽收场」排出来 ──
        //
        //   ★ v0.2.1244：**第 1 回合排在 ① 之后**（见上），第 2 回合起仍是全流程第一步。
        //
        // ★★ v0.2.1237（用户口径，逐字）：
        //   「因为谋杀的丢弃优先级太低，并且速行者、背刺和华丽收场占了三个牌位，导致第一回合如果
        //     打出足够数量的攻击牌，她只能在抽牌堆为空的时候才能打出华丽收场（不会在抽牌堆中
        //     剩余 1~6 张牌的时候使用早有准备、后空翻和杂技调整抽牌堆从而打出华丽收场）」
        //
        // **实机日志量到的根因**（v0.2.1236，mod_log 10:19:21~10:19:25 三行）：
        //   `凑华丽**凑不出来**（抽牌堆 4 张、**能量 0**、华丽收场要 0；手里的抽牌牌 [ACROBATICS:3抽1费]）`
        //   真正的堵点有两个：
        //     ① **能量被第 1 回合固定出牌吃干了**：速行者+ 是 2 费，而第 1 回合只有 2 费
        //        ⇒ 轮到这里 `energy == 0`，1 费的杂技 / 后空翻一张都排不进去；
        //     ② 抽牌堆剩 1 张时手里只有「连续反弹」这类**不抽牌**的牌，本来就没法凑。
        //   所以：窗口内**把凑华丽提到 ① 之前** —— 先花 1 费把抽牌牌打出去、把堆抽到 0、
        //   0 费的华丽收场落地；剩下的能量再交给 ①（速行者+ 这时大多打不起了，日志会写清楚，
        //   这是**为了真的打出华丽收场**而做的让步）。
        //   ⚠ 绝不降低华丽收场本身的门槛：**仍然必须真的把抽牌堆降到 0** 才进计划。
        //
        // ★★★ v0.2.1238（用户实测：「**第一回合 4~6 还是不行，0~3 才行**」）—— 这次先把算术算清：
        //
        //   **她的抽牌手段（23 张卡组里全部能减少抽牌堆张数的牌）**：
        //     杂技 ACROBATICS   1 费  抽 3
        //     后空翻 BACKFLIP   1 费  抽 2
        //     逃脱计划 ESCAPE_PLAN  **0 费**  抽 1
        //     早有准备 PREPARED  **0 费**  抽 1
        //     投掷匕首 DAGGER_THROW 1 费  抽 1
        //   （卡组里没有肾上腺素/计算下注/独门技术这类抽牌牌；进阶表只升中和·触不可及·偏折·
        //     背刺·铭记死亡，恐惧只升华丽收场 ⇒ 这五张的抽数**永远**是 3/2/1/1/1。
        //     逐条核对见 `docs/plans/cards-silent.md`。）
        //
        //   **第 1 回合的预算**（`CharBossMonster.PrepareTurn` 里给华丽猎写死的）：
        //     能量 2、起手抽 5 张。那 5 张里有三张是「永不丢弃」的固定牌位
        //     （速行者+ / 背刺 / 华丽收场）⇒ **只剩 2 个空位**能放抽牌牌。
        //     2 个空位 + 2 费的上界 = 杂技3 + 后空翻2 = **5 抽**。
        //     ⇒ **抽牌堆 6 张时本回合数学上不可能凑到 0**（跟能量无关，第 3 回合起 3 费也一样：
        //        卡在**空位**上，不是卡在能量上）。4 / 5 张也要空位里正好是对应的组合才行
        //        （4 = 杂技3+早有准备1 或 杂技3+逃脱计划1，只要 1 费；5 = 杂技3+后空翻2，要 2 费）。
        //     离线逐格验算：`.tmp\sly-grandfinale-feasibility.py`。
        //
        //   **旧代码另外两个真 bug**（实机 mod_log 10:34:48~10:35:26 全部踩到）：
        //     ① **多抽会触发洗牌**：`BossPiles.DrawWithHooks` 在抽牌堆抽空后会把**弃牌堆洗回抽牌堆**
        //        ⇒ 「抽牌堆 1 张 + 打后空翻抽 2」打完抽牌堆其实是 17 张，华丽收场照样打不出来，
        //        但旧规则 `抽数 >= 堆数` 却当成「凑成功了」（日志里那句假成功的
        //        `抽牌堆 1 ⇒ 先打[后空翻]抽空再打【华丽收场】`）。**必须正好等于。**
        //     ② **「留着」其实没留住**：判定失败时只写了「本回合不打抽牌牌（留着）」，
        //        回合结束 `DiscardHandKeepingRetain` 会把它们全丢进弃牌堆 ⇒ 下一回合白重来，
        //        只能等抽牌堆被「每回合白抽 3 张」慢慢磨到 0~3 才碰巧凑得上
        //        —— 这正是用户看到的「4~6 不行、0~3 才行」。
        //   ⇒ 这一版按用户给的补救 **a + b + c**：
        //     · a：凑不出时**真的 `EnsureRetain`**（抽牌牌与华丽收场都留到下回合）——下回合她
        //          起手白抽 3 张、玩家每打一张攻击牌还让她丢 1 抽 1 ⇒ 抽牌堆 4/5/6 下回合
        //          自然变成 1/2/3，空位也从 2 个变成 4 个左右，那时候就有解了；
        //     · b：窗口排在 ① 之前（v0.2.1237 已有），本回合真有解时能量优先给抽牌牌；
        //     · c：0 费的逃脱计划 / 早有准备**白送**，子集搜索里已经算进去（费用 0）。
        //     **不动平衡**（能量仍写死 2/2/3…）、**不改原版 `GrandFinale.IsPlayable` 的 0 条件**。
        //
        // ★★★ v0.2.1239（用户 2026-12-14 实测 + 实机 mod_log 10:44:19~10:45:22 逐行对账）：
        //   「如图，**第一回合 4~6 还是不行。为什么？需要加灯笼或准备背包吗？**」
        //   **先确认真实原因（不是猜）**：③′ 每次都进来了（日志里 10:44:43 / 10:45:05 / 10:45:13 都有
        //   `凑华丽**凑不出来**（抽牌堆 6/5/4 张…）`）⇒ **不是窗口没触发**。三处根本原因：
        //     ① **逃脱计划其实净抽 0 张**（见 `PileReduction`）：`PlayOne` 会先往堆顶塞一张「防御」
        //        再让她抽到它 ⇒ 旧算术把它算成「抽 1」，于是「杂技3 + 逃脱计划1 = 4」这种组合
        //        被当成能凑上，实际打完堆里还是 4 张 ⇒ 计划里挂着一张非法华丽收场（= 玩家看到的
        //        「意图里出现了华丽收场，实际没用出来」）。本版改成净减少量，并在收尾
        //        `DropIllegalGrandFinale` 里复核，对不上就把那张牌从计划/意图里摘掉。
        //     ② **手牌空位**：第 1 回合起手 5 张里 3 张是永不丢弃的固定牌位（速行者+ / 背刺 /
        //        华丽收场）⇒ 只剩 **2 个空位**。2 个空位撑死 `杂技3 + 后空翻2 = 5` ⇒
        //        **抽牌堆 6 张在第 1 回合无论加多少能量都凑不出来**（灯笼也没用，见下）。
        //     ③ **失败时「不用保留」**：`HoldDrawCardsForNextTurn` 按「下回合起手会抽到够用的抽牌牌」
        //        预测能凑（日志实证那句 `⇒ **能凑**（3 抽 / 1 费）⇒ 不用保留`），可是第 1 回合里
        //        玩家每打一张攻击牌「本能反应」就丢 1 抽 1，堆顶那几张早就被抽走了 ⇒ 预测与
        //        实际不符，于是什么也没留下来、下回合又从零开始。
        //   **结论（算术见 `docs` 与本文件注释）**：只换**灯笼**解决不了 6（能量不是瓶颈，空位才是）；
        //   必须换**准备背包 `BagOfPreparation`**（战斗开始多抽 2 张 ⇒ 起手 7 张 ⇒ **4 个空位**
        //   ⇒ 杂技3 + 后空翻2 + 早有准备1 = **正好 6**）。已按用户授权把「锚」换成准备背包
        //   （见 `GrandFinaleSilentScript.Relics()`），并在 `CharBossMonster.PrepareTurn` 里
        //   给她的**写死起手张数**加了这 2 张（原版那条遗物钩子对影子玩家不派发）。
        // ★★★ v0.2.1249（用户 2026-12-14，逐字）：「怎么**抽牌堆剩 7 张也开始凑了**，我希望
        //   **只有剩 0~6 张的时候能打出华丽**，不然有点太强了」⇒ **8 → 6**（驳回 v0.2.1238 的 1~8）。
        //
        //   为什么这一行就是唯一的权威：
        //     · ② （抽牌堆为空 ⇒ 立刻打）要求 `drawLeft == 0`；
        //     · ③′ 这一段是**唯一**能把「凑华丽」的抽牌牌 + 华丽收场排进计划的入口，而它的闸门就是
        //       `drawLeft <= FinaleWindowMax`；`TryPlanGrandFinaleDraws` / `TryFindExactChain`
        //       只在这段里面被调用，别处一个调用点都没有；
        //     · 意图（`BossIntentBuilder` / `PublishVanillaIntents`）只画 `Plan` 里的牌，
        //       而 `Plan` 里只有 ②/③′ 会塞进华丽收场 ⇒ **堆 ≥7 时计划里没有它 ⇒ 意图里也不显示**
        //       （收尾还有 `DropIllegalGrandFinale` / 执行期 `PruneUnplayableGrandFinale` 两道复核兜底）。
        //   ⚠ 0~6 的覆盖率**没有变差**：牌序（`GrandFinaleSilentScript.DrawOrder` 尾 7 格模板）本来就是
        //     按 P=0~6 逐格设计的，静态 7/7 全绿（v0.2.1245 表）；
        //     v0.2.1238 扩到 8 只是把 7~8 两格也「碰运气凑」，现在按用户口径收回。
        // ★ v0.2.1255：常量提到类级（`FinaleWindowMax`），这样 `FindGrandFinaleInDrawPile` 与这里
        //   用的是**同一个数**（以前是方法内的局部 const，另一处只能硬写 6）。
        //   v0.2.1249：8 → 6（只允许 0~6 张时凑华丽）。

        bool holdDraws = false;
        // ★★★ v0.2.1255：`finaleForPlan` = 手里那张**或**抽牌堆里那张（后者见上面 `finaleInPile` 的注释）。
        var finaleForPlan = finale ?? finaleInPile;
        if (!finalePlayed && finaleForPlan != null && drawLeft > 0
            && !(finale != null && used.Contains(finale)) && drawLeft <= FinaleWindowMax)
        {
            int beforeDraw = drawLeft;
            if (finale == null && finaleInPile != null)
            {
                Logger.Log($"[CharBoss] 华丽猎：抽牌堆 {drawLeft} 张、**华丽收场还在抽牌堆里**" +
                           $"（堆内第 {PileIndexInDrawPile(pcs, finaleInPile)} 位）⇒ 照样凑：" +
                           "把它正好抽到手里（抽牌堆抽到 0 必然包含它）就能打，窗口仍是 0~6");
            }
            string failReason;
            if (TryPlanGrandFinaleDraws(boss, pcs, hand, finaleForPlan, finaleCost,
                                        ref energy, ref drawLeft, result, used, out failReason))
            {
                if (drawLeft <= 0 && finaleCost <= energy && !used.Contains(finaleForPlan))
                {
                    if (TryAdd(boss, finaleForPlan, ref energy, result, used,
                               finale != null ? "凑华丽成功 ⇒ 华丽收场" : "凑华丽成功（华丽收场是从抽牌堆里抽上来的）⇒ 华丽收场"))
                    {
                        finalePlayed = true;
                        Logger.Log($"[CharBoss] 华丽猎：抽牌堆 {beforeDraw} ⇒ 先打" +
                                   $"[{DescribeDrawers(DrawersInPlan(result))}]抽 {beforeDraw} 张 " +
                                   $"⇒ 抽牌堆 0 ⇒ 打【{TitleOf(finaleForPlan)}】");
                    }
                }
                else
                {
                    Logger.Log($"[CharBoss] 华丽猎：抽牌堆 {beforeDraw} ⇒ 抽牌牌已排好，但抽完剩 " +
                               $"{Math.Max(0, drawLeft)} 张（能量 {energy}）⇒ 这次凑不到 0，华丽收场留手");
                    holdDraws = true;
                    HoldDrawCardsForNextTurn(boss, pcs, hand, beforeDraw, energy, "抽完没到 0", used);
                }
            }
            else
            {
                // 凑不出来 ⇒ 本回合**一张抽牌牌都不打**（抽牌牌本身**不再无条件打「保留」**，见 v0.2.1255）。
                holdDraws = true;
                HoldDrawCardsForNextTurn(boss, pcs, hand, beforeDraw, energy, failReason, used);
            }
        }

        // ── ①（原位置）★ v0.2.1244：整段**上移到 ③′ 之前**（用户口径「速行者和刺杀最先出」）。
        //   留这条注释只是为了让人别再在这里补一份 —— 第 1 回合的速行者+/背刺已经在上面打掉了，
        //   这里再写一遍只会在日志里出现两次「第 1 回合固定出牌」。

        // ── ③ 凑华丽（常规路径）★ v0.2.1238：**已删除**（整段变成死代码） ──
        //
        // 用户 2026-12-03：「最后几张牌时，她会尽量凑出能打华丽的方法（选择出或者不出杂技早有准备和后空翻）」
        // v0.2.1237 时这段只剩「抽牌堆 7~8 张」那一档（`NearEnd = 8`）；v0.2.1238 把 ③′ 的窗口
        // 从 1~6 扩到 **1~8** ⇒ `comboFirst` 对 1~8 张恒为真、对 >8 张恒为假，
        // 这段的判据 `!comboFirst && drawLeft <= 8` **永远不成立**。
        // 与其留一段跑不到的分支（还会让日志看着像有两套凑华丽），不如删掉：
        // 7~8 张现在也走 ③′，而且是在 **① 吃能量之前**判的，比原来「等速行者+ 花完再看」更准。

        // ── ④ 剩下的能量按价值序贪心（含**投掷匕首** —— 它既是伤害牌又是抽牌牌） ──
        //
        // ★★★ v0.2.1243（实机 mod_log 12:13:55 对账，详见 <see cref="IsDrawCardEntry"/> 的注释）：
        //   `PlayOrder` 里有「投掷匕首」，而 ④′ 的留手闸门 `holdDraws` 只盖住 ④′ 那四张
        //   ⇒ 抽牌堆见底 + 手里有华丽收场时，她照样把匕首当伤害牌烧掉（抽牌堆 3 → 2），
        //   而 P=3/2/1 的唯一解就是匕首 ⇒ 这一手白扔。这里补上闸门：**窗口内跳过抽牌牌**。
        // ★ v0.2.1255：这里要看 `finaleForPlan`（手里那张 **或** 抽牌堆里那张）—— 否则「华丽收场在
        //   抽牌堆里、这一手又凑不出」时保护闸门是关的，④ 会把抽牌牌当燃料烧掉，下一手更难凑。
        bool protectDrawCards = ProtectDrawCards(finaleForPlan, finalePlayed, drawLeftBefore,
                                                 GrandFinaleSilentScript.DrawCardProtectPileMax);
        // ★★★ v0.2.1244（用户 2026-12-14：「**投掷匕首抽多了？**」）：**抽牌堆已经空了就一张抽牌牌都不打**。
        //
        //   实机 mod_log 12:36:39 / 12:37:27 / 12:38:15 三版计划都是一样的形状：
        //     `[ACROBATICS, SPEEDSTER, BACKSTAB, DAGGER_THROW]`，抽牌堆 3 张
        //     ⇒ 杂技净抽 3 把堆打空（**那一手本来正好能接华丽收场**），紧接着**投掷匕首又抽 1**
        //     ⇒ `BossPiles.DrawWithHooks` 发现抽牌堆空了就把**弃牌堆 13 张洗回抽牌堆**
        //     ⇒ 玩家看到抽牌堆从 0 一下跳回十几张、「怎么还在抽」= 用户说的「抽多了」。
        //   现在：③′ 之后 `drawLeft` 就是「这一手打完还剩几张」，**只要它已经是 0**，
        //   ④/④′ 里的抽牌牌一律跳过（多抽一张只会触发洗牌，既白花能量又打乱牌序）。
        bool pileWillBeEmpty = drawLeft <= 0;
        if (pileWillBeEmpty && _fuelSkipLogs < 40)
        {
            _fuelSkipLogs++;
            Logger.Log("[CharBoss] 华丽猎 AI：这一手已经把抽牌堆抽到 0 张 ⇒ **不再打任何抽牌牌**" +
                       "（多抽一张会触发洗牌、把弃牌堆洗回抽牌堆，反而不为空，也白花能量）");
        }
        foreach (var entry in PlayOrder)
        {
            var card = FindInHand(hand, entry);
            if (card == null || used.Contains(card)) continue;
            if (pileWillBeEmpty && IsDrawCardEntry(entry)) continue;      // ★ v0.2.1244：过抽会洗牌
            if (protectDrawCards && IsDrawCardEntry(entry))
            {
                // 只记一行（每回合最多一次），让人一眼看出「她没把匕首烧掉」是有意的
                if (_fuelSkipLogs++ < 40)
                {
                    Logger.Log($"[CharBoss] 华丽猎 AI：抽牌堆 {drawLeftBefore} 张 + 华丽收场在手" +
                               $" ⇒ **不把「{TitleOf(card)}」当燃料烧**（它是凑华丽要用的抽牌牌，" +
                               $"跳过价值序这一张；除非这一手正好能用它把抽牌堆抽到 0）");
                }
                continue;
            }
            if (!TryAdd(boss, card, ref energy, result, used, "价值序")) continue;
        }

        // ── ④′ 抽牌牌：**平时照常打**（0 费的先打），只有「凑华丽」判定要留着时才跳过 ──
        //   ★ v0.2.1068：华丽收场**已经打出去**时也不打抽牌牌 —— 她的抽牌堆刚被抽空，
        //  这时候抽只会在弃牌堆里翻，白花能量（剩下的能量交给 ④″ 补格挡/输出）。
        if (!holdDraws && !finalePlayed && !protectDrawCards && !pileWillBeEmpty)
        {
            foreach (var entry in DrawCardOrder)
            {
                var card = FindInHand(hand, entry);
                if (card == null || used.Contains(card)) continue;
                if (!TryAdd(boss, card, ref energy, result, used, "抽牌牌")) continue;
            }
        }

        // ── ④″ 还有能量时，手里剩下的牌按「费用低→高」补完（避免留下能量不用） ──
        foreach (var card in hand.OrderBy(CostOf).ThenBy(Entry, StringComparer.Ordinal))
        {
            if (used.Contains(card)) continue;
            if (Entry(card) == GrandFinale) continue;         // 华丽收场只经 ②/③ 打
            if (DrawsOf(Entry(card)) > 0) continue;           // 抽牌牌已在 ④′ 处理
            if (!TryAdd(boss, card, ref energy, result, used, "补完剩余能量")) continue;
        }

        // ── ④‴ ★★★ v0.2.1255：**「抽牌牌一律打保留」整条撤掉**（用户 2026-12-14 口径）──
        //   v0.2.1243 起这里有一条「抽牌堆 ≤ 16 张 ⇒ 手里没打的抽牌牌全部 EnsureRetain」。
        //   用户原话：「**后空翻和杂技为什么有保留？**是你为了保证一定能华出来吗？没这个必要吧，
        //     肯定有不用给它们保留就能保证一定能华出来的方案 —— 杂技放倒数第七，只要抽到它就说明
        //     抽牌堆中的牌小于等于 6 了，然后打杂技抽上来后空翻、投掷匕首、早有准备，肯定能凑出来啊」
        //   ⇒ 现在只有**这一手真的要用的那几张**才可能被保护（`PriorityFor` 的动态保护，
        //     由 `PublishFinalePieces` 登记），**不再有任何「一律保留」**。
        //   ⚠ 「保留」是打在卡牌实例上的关键字、原版没有撤销路径 ⇒ 以前被它摸到过的抽牌牌照就会
        //     每回合自动留手；这一条撤掉以后，新开一场战斗的抽牌牌就不会再被加「保留」了。
        //   模拟验收见 `.tmp\sly-v1255-sim.py`（与 ④/⑤/⑦ 同一张表）。

        // ★★ v0.2.1239（用户 2026-12-14：「如图，**意图里出现了华丽收场**，但实际没用出来」）：
        //   收尾再**复核一遍**：计划里只要有【华丽收场】，就必须保证它出牌那一刻抽牌堆**真的是 0**
        //   （原版 `GrandFinale.IsPlayable` 的条件，我们没有也不会改）。判据用「计划里所有抽牌牌的
        //   **净减少量**」（`PileReduction`，逃脱计划算 0）—— 对不上就把它从计划里摘掉，
        //   意图与牌面预览也跟着消失，玩家不会再看到一个她实际打不出来的大招。见 `DropIllegalGrandFinale`。
        // ★★ v0.2.1244：把「这一手凑华丽真正要用的那几张抽牌牌」交给丢弃规则
        //   （`GrandFinaleSilentScript.PriorityFor` 的动态保护只看这一份集合）。
        //   华丽收场已经打出去了 ⇒ 这一手没有要保护的东西（清空）。
        //   ⚠ 必须在 `DropIllegalGrandFinale` **之后**：被摘掉【华丽收场】那一版计划里剩下的
        //     抽牌牌就不再是「凑华丽的零件」了，不该继续冻结。
        // ★★★ v0.2.1256（用户澄清：图 3 的框没问题，只是「本来就不会出」的牌该是暗的）：
        //   **她自己那一笔弃牌（生存者/杂技/早有准备/投掷匕首）会弃掉的那张，本回合打不出来**
        //   ⇒ 先从计划里摘掉（手牌栏按「不在计划 ⇒ 压暗」自然画暗），再复核华丽收场合法性
        //   （摘掉的可能正是一张抽牌牌，净减少量跟着变）。见 `PruneSelfDiscarded` 的注释。
        // ★★★ v0.2.1258（用户：「这怎么 2 张华不出来了，不是有早有准备吗？」）：
        //   **`PublishFinalePieces` 必须在 `PruneSelfDiscarded` _之前_ 也跑一次。**
        //   实机 mod_log 21:16:30 的完整链条（抽牌堆 2、手牌 [GRAND_FINALE, DAGGER_THROW, DEFEND_SILENT]）：
        //     ① 连锁搜出 `DAGGER_THROW → PREPARED`（2 抽 ⇒ 正好抽空）⇒ 计划 = [DAGGER_THROW, PREPARED, GRAND_FINALE, DEFEND_SILENT]
        //     ② `PruneSelfDiscarded` 预测「投掷匕首的『弃 1 张』」会弃掉谁 —— 候选
        //        = 手牌剩的 [GRAND_FINALE, DEFEND_SILENT] + 它自己抽上来的 [PREPARED]；
        //        而 `FinalePieces` 此刻还是**上一手**那份（空）⇒ `PriorityFor("PREPARED")` = 1（可丢）
        //        ⇒ `SelectorTier` 都是 0 ⇒ 排到 `CostOf` 那一档时 **PREPARED(0 费) 排在 DEFEND_SILENT(1 费) 前面**
        //        ⇒ 误判成「投掷匕首会弃掉 PREPARED」⇒ 把链上那张从计划里摘掉；
        //     ③ 紧接着 `DropIllegalGrandFinale` 只看到 1 张净抽 ⇒ 判「华丽收场打不出来」⇒ 把华丽收场也摘掉。
        //     ⇒ 用户看到的「堆 2、手里有早有准备（其实是抽上来的那张）却凑不出来」。
        //   先公布这一份「要保护的抽牌牌」，预测与真正的 `Order` 就都用当前这份计划 ⇒
        //   弃的一定是 `DEFEND_SILENT`（9 档），链与华丽收场都保住。
        //   末尾（`DropIllegalGrandFinale` 之后）**还要再公布一次**：万一华丽收场真被摘掉，
        //   剩下的抽牌牌就不再是「凑华丽的零件」，不该继续冻结。
        PublishFinalePieces(boss, result, finalePlayed);
        result = PruneSelfDiscarded(boss, pcs, result);
        result = DropIllegalGrandFinale(boss, result, drawLeftBefore);
        PublishFinalePieces(boss, result, finalePlayed);

        return Finish(boss, result);
    }

    /// <summary>
    /// ★★★ v0.2.1244：把「这一手凑华丽要用的抽牌牌」写进
    /// <see cref="GrandFinaleSilentScript.NoteFinalePieces"/>（现代保护规则唯一的输入）。
    ///
    /// 口径（用户 2026-12-14）：「只有**抽牌堆 ≤ 窗口上限**且手里有华丽收场时，保护**当前这一手
    /// 真正需要的那几张抽牌牌**（即 `TryFindExactChain` / `TryPlanGrandFinaleDraws` 选出来的那个子集），
    /// 其余抽牌牌**可丢**」。所以：
    ///   · 华丽收场**已打出** ⇒ 空集合（什么都不保护）；
    ///   · 否则 = 计划里那几张抽牌牌的 entry（连锁搜索选出来的就是它们，`used` 里的那张也算了）；
    ///   · 计划里一张抽牌牌都没有（抽牌堆还长 / 这一手排不进去）⇒ 空集合 ⇒ 它们全部可丢
    ///     —— 这正是「手里永远有东西可丢」的来源。
    /// 纯读计划（计划本身由同步状态算出）⇒ 联机两端一致。
    /// </summary>
    private static void PublishFinalePieces(CharBossMonster boss, List<PlannedPlay> plan, bool finalePlayed)
    {
        try
        {
            var pieces = new HashSet<string>(StringComparer.Ordinal);
            if (plan != null)
            {
                // ★★★ v0.2.1258：**不再因为「华丽收场已经排进计划」就把整份保护清空**。
                //   要保护的是「**排在华丽收场之前**的那几张抽牌牌」—— 它们就是这一手凑华丽的链，
                //   链在执行期间必须挺过她自己那笔『弃 1 张』（投掷匕首 / 杂技 / 早有准备）
                //   以及玩家攻击牌触发的「本能反应」丢弃。
                //   之前的 `!finalePlayed` 条件让这一整段在「凑成功」那一拍变成空集合 ⇒
                //   实机 21:16:30：`FinalePieces` 空 ⇒ `PREPARED` 判成可丢 ⇒ 被投掷匕首弃掉 ⇒ 链断。
                //   ✗ 华丽收场**不在计划里**（凑失败/窗口外）⇒ 什么都不保护（一行不变）。
                //   ✗ 华丽收场之后的抽牌牌 ⇒ 不保护（那时堆已经空了，保护没意义）。
                int finaleIndex = plan.Count;
                for (int i = 0; i < plan.Count; i++)
                {
                    var play = plan[i];
                    if (play?.Card != null && Entry(play.Card) == GrandFinale)
                    {
                        finaleIndex = i;
                        break;
                    }
                }
                for (int i = 0; i < finaleIndex && i < plan.Count; i++)
                {
                    var play = plan[i];
                    if (play?.Card == null) continue;
                    string e = Entry(play.Card);
                    if (GrandFinaleSilentScript.IsDrawCardEntry(e)) pieces.Add(e);
                }
            }
            GrandFinaleSilentScript.NoteFinalePieces(boss, pieces);
            if (pieces.Count > 0 && _finalePieceLogs++ < 40)
            {
                Logger.Log($"[CharBoss] 华丽猎：这一手凑华丽要用 [{string.Join(",", pieces)}]" +
                           $"（{(!finalePlayed ? "华丽收场未排进计划" : "含【华丽收场】之前那张链")}）" +
                           " ⇒ 只有它们被冻结成永不丢（动态保护），其余抽牌牌照常可丢");
            }
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 华丽猎：登记动态保护集合失败（不影响出牌）: " + e.Message);
        }
    }

    private static int _finalePieceLogs;

    // ═══════════════════════════════════════════════════════════════════════
    // ★★★ v0.2.1256：**她自己那一笔「弃 1 张」会弃掉的牌，本回合不打 ⇒ 从计划里摘掉**
    //
    // 用户澄清（逐字）：「**图 3 的框标的没有问题**，只是**偏折本来就不会出（因为会被生存者弃）
    // 所以应该是暗的**，但**框还是应该标的**，这两个不矛盾」。
    //
    // ## 根因（为什么那张牌本来是亮的）
    //   手牌栏的「亮 / 暗」判据是**在不在 `boss.Plan` 里**（`BossHandPanel.IsBright` /
    //   `BossHandCard.ApplyCardFade`，构建卡面时 `cardNode.Modulate = 亮=纯白 / 暗=(0.42,0.42,0.48,0.85)`）。
    //   而 `Plan` 是**按剧本顺序贪心排出来的一整手**，它**没有模拟她自己那笔弃牌**：
    //   那一手排出来是 `[SURVIVOR, DEFLECT]`（生存者 → 偏折），可真正出牌时
    //   「生存者」的『弃 1 张』走的是原版 `CardSelectCmd.FromHandForDiscard` →
    //   `BossCardSelector`（**另一套排序**），它把偏折丢了 ⇒ 出牌循环走到偏折时
    //   `pcs.Hand.Cards` 里已经没有它了（`CharBossMonster` 出牌循环里那行
    //   `if (!pcs.Hand.Cards.Any(...)) { Plan.Remove(play); continue; }`）⇒ **一张都不打**，
    //   可计划里还挂着它 ⇒ 卡面一直是亮的。
    //
    // ## 修法（在计划层，不在 UI 层）
    //   `PruneSelfDiscarded` 把会被她自己弃掉的牌**从 `Plan` 里摘掉** ⇒
    //     · 手牌栏按「不在 `Plan` ⇒ 压暗」自然画暗（不新造第二套亮暗判据）；
    //     · 它的意图行也跟着消失（玩家不会看到一个她根本不出的牌下面的格挡/伤害数字）；
    //     · 「框照标」完全不受影响 —— 框是 `BossSlyPreview` 按 `BossPiles.WorstOf` 算的，
    //       跟 `Plan` 无关；框色按**压暗后的卡面 modulate** 反向补偿（`BossHandCard.SetCardFrame`）。
    //
    //   出牌行为**零变化**：出牌循环走到那张牌时本来就会因为「不在手牌」把它 `Plan.Remove`
    //   然后 `continue`，结果完全一致。
    //
    // ## 判据（全是权威口径，一条新规则都没有）
    //   「谁会被弃掉」= `BossCardSelector.PredictDiscardPick`，它内部就是本类之外那套
    //   `Order` 排序 + `GuardDiscardPick`（华丽收场只要还有别的候选就不选）。
    //   候选 = 打出那张牌那一刻她手里的牌（起始手牌 − 计划里已经打掉的，含它自己）
    //        + 它自己会先抽上来的那几张（杂技 3 / 早有准备 1 / 投掷匕首 1，走 `DrawsOf`）。
    //   纯读同步状态（手牌 / 抽牌堆 / 写死的优先级表）⇒ 联机两端逐字节一致、不消耗随机数。
    // ═══════════════════════════════════════════════════════════════════════

    /// <summary>
    /// 「自己会弃 1 张」的牌（和 v0.2.1255 那道已被撤掉的 UI 闸门用的是同一份名单）。
    /// ★★★ v0.2.1257：**`SURVIVOR` 从名单里去掉** —— 生存者已不在她的卡组里
    /// （下标 3 换成 `DEFEND_SILENT`，防御**不弃牌**）。现在这份名单正好是
    /// **杂技 / 早有准备 / 投掷匕首** 三张（它们仍然各弃 1 张 ⇒ 华丽收场照样要护，
    /// 见 `BossCardSelector.GuardDiscardPick`）。
    /// </summary>
    private static bool IsSelfDiscardEntry(string entry)
        => entry == "ACROBATICS" || entry == "PREPARED" || entry == "DAGGER_THROW";

    private static int _selfDiscardLogs;

    /// <summary>
    /// 把「她自己那笔弃牌会弃掉、因此本回合根本打不出来」的牌从计划里摘掉（就地修改并返回）。
    /// 见上面那一大段注释（v0.2.1256）。
    /// </summary>
    private static List<PlannedPlay> PruneSelfDiscarded(CharBossMonster boss, PlayerCombatState pcs,
        List<PlannedPlay> plan)
    {
        try
        {
            if (plan == null || plan.Count == 0) return plan ?? new List<PlannedPlay>();

            var handAtStart = new List<CardModel>();
            try { foreach (var c in pcs.Hand.Cards) if (c != null) handAtStart.Add(c); }
            catch { return plan; }

            int turn = boss.TurnNumber;
            for (int i = 0; i < plan.Count; i++)
            {
                var card = plan[i]?.Card;
                string entry = Entry(card);
                if (!IsSelfDiscardEntry(entry)) continue;

                // ① 打出它那一刻她手里的牌 = 起始手牌 − 计划里已经打掉的（下标 0..i，含它自己）
                var cand = new List<CardModel>();
                foreach (var c in handAtStart)
                {
                    bool spent = false;
                    for (int k = 0; k <= i && k < plan.Count; k++)
                    {
                        if (plan[k] != null && ReferenceEquals(plan[k].Card, c)) { spent = true; break; }
                    }
                    if (!spent) cand.Add(c);
                }
                // ② 它自己会先抽上来的那几张也进候选（杂技 抽 3 弃 1 / 早有准备 抽 1 弃 1 /
                //    投掷匕首 抽 1 弃 1）—— 抽牌堆此刻的顺序就是她真正会抽到的顺序。
                try
                {
                    int draws = DrawsOf(entry);
                    var pile = pcs.DrawPile.Cards;
                    for (int d = 0; d < draws && d < pile.Count; d++)
                    {
                        if (pile[d] != null) cand.Add(pile[d]);
                    }
                }
                catch { /* 取不到抽牌堆就只按手里的牌预测 */ }
                if (cand.Count == 0) continue;

                // ③ 预测「这一笔会弃掉谁」—— 复用 BossCardSelector 自己那套排序 + 硬规则。
                //    保护序要用**正在算的这一份计划**（`boss.Plan` 此刻还是上一回合那份）。
                HashSet<CardModel>? plannedNow = null;
                try
                {
                    plannedNow = new HashSet<CardModel>();
                    foreach (var p in plan)
                        if (p?.Card != null) plannedNow.Add(p.Card);
                }
                catch { plannedNow = null; }

                var pick = BossCardSelector.PredictDiscardPick(boss, turn, cand, plannedNow);
                if (pick == null) continue;

                // ④ 弃的是计划里排在它后面的那张 ⇒ 那张本回合打不出来，摘掉
                int at = -1;
                for (int k = i + 1; k < plan.Count; k++)
                {
                    if (plan[k] != null && ReferenceEquals(plan[k].Card, pick)) { at = k; break; }
                }
                if (at < 0) continue;      // 弃的是本来就不在计划里的牌 ⇒ 计划不用改

                plan.RemoveAt(at);
                if (_selfDiscardLogs++ < 40)
                {
                    Logger.Log($"[CharBoss] 华丽猎 AI：她自己的「{entry}」会弃掉【{Entry(pick)}】" +
                               "（判据 = BossCardSelector 那套排序 + 华丽收场硬规则）" +
                               $"⇒ 那张牌本回合**打不出来** ⇒ 从计划里摘掉（手牌栏按「不在计划 ⇒ 压暗」画暗，" +
                               "红/金框照旧标在它上面）");
                }
            }
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 华丽猎 AI：摘「会被自己弃掉的牌」失败（计划保持不变）: " + e.Message);
        }
        return plan;
    }

    /// <summary>
    /// 把「这一手打不出来」的【华丽收场】从计划里摘掉（连带它的意图）。
    ///
    /// ★ v0.2.1239：**为什么需要这一步**。她这一手里的抽牌牌是否能把抽牌堆正好抽到 0，
    ///   规划期是「预估」的；一旦预估与实际不符（最典型：逃脱计划其实净抽 0 张、
    ///   或者多抽一张触发洗牌把弃牌堆洗回抽牌堆），计划里就挂着一张**非法**的华丽收场 ⇒
    ///   意图/卡面照旧显示（60→90 的大招），出牌时原版 `IsPlayable` 却是假 ⇒ 玩家看到的就是
    ///   「**意图有病、实际没用**」。这里用「计划里抽牌牌的净减少量」把它复核掉。
    ///
    /// 返回新的计划（原列表可能被就地修改）。纯读同步状态（抽牌堆张数 + 牌名）⇒ 联机确定性不变。
    /// </summary>
    private static List<PlannedPlay> DropIllegalGrandFinale(CharBossMonster boss, List<PlannedPlay> plan, int pileBefore)
    {
        try
        {
            if (plan == null || plan.Count == 0) return plan ?? new List<PlannedPlay>();

            PlannedPlay? finalePlay = null;
            int finaleIndex = -1;
            for (int i = 0; i < plan.Count; i++)
            {
                if (plan[i]?.Card == null) continue;
                if (Entry(plan[i].Card) != GrandFinale) continue;
                finalePlay = plan[i];
                finaleIndex = i;
                break;
            }
            int netReduction = 0;
            // ★★★ v0.2.1244（bug 修）：**只算【华丽收场】之前**那些抽牌牌的净减少量。
            //   旧版把整份计划的净减少量都加了起来 —— 于是实机 mod_log 12:36:39 / 12:37:27 /
            //   12:38:15 每一版计划都命中同一句假警报：
            //     `⚠ 这一手里的【华丽收场】打不出来（当前抽牌堆 3 张，这一手只能净抽掉 4 张
            //      ⇒ 打完还剩 0 张…）⇒ 把它从计划里摘掉`
            //   而那一刻计划是 `[ACROBATICS, GRAND_FINALE, SPEEDSTER, BACKSTAB, DAGGER_THROW]`：
            //   杂技净抽 3 正好把抽牌堆抽到 0（华丽收场合法），**投掷匕首是在华丽收场之后才打的**，
            //   它那 1 张根本不影响合法性 ⇒ 4 是把「之后的牌」也算了进去 ⇒ 华丽收场被冤枉摘掉，
            //   玩家于是看到「她明明能打却一直不打」。
            //   同一个口径 `PruneUnplayableGrandFinale` 早就用对了（只算 finaleIndex 之前那几张）。
            for (int i = 0; i < finaleIndex && i < plan.Count; i++)
            {
                var play = plan[i];
                if (play?.Card == null) continue;
                netReduction += PileReduction(Entry(play.Card));
            }
            if (finalePlay == null) return plan;
            if (pileBefore - netReduction == 0) return plan;      // 正好抽空 ⇒ 合法

            int after = pileBefore - netReduction;
            Logger.Log($"[CharBoss] 华丽猎 AI：⚠ 这一手里的【华丽收场】**打不出来**" +
                       $"（当前抽牌堆 {pileBefore} 张，这一手只能净抽掉 {netReduction} 张" +
                       $" ⇒ 打完还剩 {Math.Max(0, after)} 张；原版条件要求抽牌堆为空）" +
                       " ⇒ **把它从计划里摘掉**，意图里也不再显示（否则玩家会看到一个她实际打不出的意图）");
            plan.Remove(finalePlay);
            return plan;
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 华丽猎 AI：复核华丽收场合法性失败（计划保持不变）: " + e.Message);
            return plan;
        }
    }

    /// <summary>
    /// 「凑华丽」：把手里能抽牌的牌**按子集**试一遍 —— 只有当「打完正好把抽牌堆抽空
    /// **且**还留着打华丽收场的能量」时才真的打；凑不出来就一张都不打（用户口径：
    /// 「选择出或者不出杂技 / 早有准备 / 后空翻」）。
    ///
    /// ★ v0.2.1066（用户：「可以打出华丽的窗口有点儿少，按理说那三张抽牌卡
    ///   （早有准备抽1、后空翻抽2、杂技抽3）在不同排列组合下可以覆盖 1～6 抽，
    ///   也就是说华丽应该在六种情况下都可以被打出，但实际上只有三种」）：
    ///   原来这里是**贪心**（按「抽得多 → 便宜」一张张往下拿），只要第一张选得不对
    ///   （例如抽牌堆只剩 4 张却先拿了抽 3 的杂技、再拿抽 2 的后空翻 ⇒ 花 2 费）
    ///   就算不出「杂技 + 早有准备 = 4 抽只花 1 费」这种更省的组合 ⇒ 一半的窗口白丢。
    ///   ⇒ 改成**子集搜索**（手牌里能抽牌的牌最多 4~5 张 ⇒ 最多 32 个组合，开销可忽略）。
    ///
    /// ★★★ v0.2.1238（用户实测「4~6 还是不行、0~3 才行」）：判据从 `draws >= drawLeft`
    ///   改成 **`draws == drawLeft`（必须正好）**，原因见 ③′ 那段注释的算术 ——
    ///   `BossPiles.DrawWithHooks` 在抽牌堆抽空后会把**弃牌堆洗回抽牌堆**，
    ///   所以「抽牌堆 1 张 + 打后空翻抽 2」这种**多抽 1 张**的组合打完抽牌堆是 17 张（不是 0），
    ///   华丽收场照样打不出来；旧判据却把它当成「凑成功了」（实机 mod_log 10:35:26 那行假成功
    ///   `抽牌堆 1 ⇒ 先打[后空翻]抽空再打【华丽收场】` 就是它）。
    ///   顺带保留原来那条 tiebreak（**最省能量 → 张数最少 → 抽得最少**）。
    ///
    /// 返回 <c>true</c> = 凑得出来、抽牌牌已经进了计划（此时本回合不再按常规打抽牌牌）；
    /// 返回 <c>false</c> = 凑不出来，<paramref name="failReason"/> 里带一句人话的原因
    /// （调用方据此决定「保留到下回合」，见 <see cref="HoldDrawCardsForNextTurn"/>）。
    /// </summary>
    private static bool TryPlanGrandFinaleDraws(CharBossMonster boss, PlayerCombatState pcs,
        List<CardModel> hand, CardModel finale, int finaleCost,
        ref int energy, ref int drawLeft, List<PlannedPlay> result, HashSet<CardModel> used,
        out string failReason)
    {
        failReason = string.Empty;

        // 可用的抽牌牌（手牌顺序，保证确定性）
        var drawers = DrawersIn(hand, used);
        if (drawers.Count == 0)
        {
            failReason = "手里一张抽牌牌都没有";
            Logger.Log($"[CharBoss] 华丽猎 AI：凑华丽**凑不出来**（抽牌堆 {drawLeft} 张、能量 {energy}、" +
                       "手里**没有**能把抽牌堆净减少的牌：杂技 / 早有准备 / 后空翻 / 投掷匕首" +
                       "（★ v0.2.1280 起逃脱计划按卡面算**净 1**：不再先塞一张防御））⇒ 本回合没有牌能把抽牌堆抽到 0");
            return false;
        }

        int bestMask = 0, bestCost = int.MaxValue, bestCount = int.MaxValue, bestDraws = int.MaxValue;
        // 只因为「多抽会洗牌」被否掉的、最接近的那一组（纯日志用，让人一眼看出差在哪）
        int nearMask = 0, nearDraws = int.MaxValue, nearCost = int.MaxValue, nearOver = int.MaxValue;

        for (int mask = 1; mask < (1 << drawers.Count); mask++)
        {
            int cost = 0, draws = 0, count = 0;
            for (int i = 0; i < drawers.Count; i++)
            {
                if ((mask & (1 << i)) == 0) continue;
                cost += CostOf(drawers[i]);
                draws += PileReduction(Entry(drawers[i]));   // ★ v0.2.1239：净减少（逃脱计划 = 0）
                count++;
            }
            if (cost > energy) continue;                       // 这几张都打不起
            if (finaleCost > energy - cost) continue;          // 抽完就没费打华丽收场了

            // ★ v0.2.1238：**必须正好等于**（多抽一张会触发洗牌，抽牌堆反而不为 0）
            if (draws != drawLeft)
            {
                if (draws > drawLeft)
                {
                    int over = draws - drawLeft;
                    bool nearer = over < nearOver
                               || (over == nearOver && cost < nearCost);
                    if (nearer) { nearMask = mask; nearDraws = draws; nearCost = cost; nearOver = over; }
                }
                continue;
            }

            bool better = cost < bestCost
                       || (cost == bestCost && count < bestCount)
                       || (cost == bestCost && count == bestCount && draws < bestDraws);
            if (!better) continue;
            bestMask = mask; bestCost = cost; bestCount = count; bestDraws = draws;
        }

        if (bestMask == 0)
        {
            // ── ★★ v0.2.1241：手牌内凑不出来 ⇒ 把「打出去之后会抽上来的那几张」也算进来（连锁搜索） ──
            //
            // 为什么必须有这一段：她这一手能抽到的牌是**确定**的（抽牌堆是同步的固定顺序），
            // 所以「打杂技抽上来的 3 张里正好有一张早有准备」这种**连锁**是**可预知**的。
            // 旧版只看手里现成的牌 ⇒ 「堆 4、手里只有杂技(3)」被判死，其实 杂技→(抽到早有准备)→早有准备
            // = 3+1 = 4 正好抽空（实机日志 mod_log 11:21:01 那一手就是这样被放弃的）。
            var chain = TryFindExactChain(hand, pcs, energy, finaleCost, drawLeft,
                                          out int chainCost, out string chainTrace);
            if (chain != null && chain.Count > 0)
            {
                Logger.Log($"[CharBoss] 华丽猎 AI：凑华丽（**连锁**）⇒ 选这 {chain.Count} 张 " +
                           $"[{string.Join("→", chain.Select(Entry))}]（共 {chainTrace}，" +
                           $"抽牌堆 {drawLeft} 张 ⇒ 正好抽空，之后还剩 {energy - chainCost} 费打华丽收场）");
                foreach (var card in chain)
                {
                    int c = CostOf(card);
                    if (!TryAdd(boss, card, ref energy, result, used, "凑华丽（连锁）：先抽牌")) continue;
                    drawLeft = Math.Max(0, drawLeft - PileReduction(Entry(card)));
                    Logger.Log($"[CharBoss] 华丽猎 AI：凑华丽（连锁）⇒ 打 {Entry(card)}" +
                               $"（净抽掉 {PileReduction(Entry(card))} 张，花费 {c}）" +
                               $"⇒ 抽牌堆剩 {drawLeft}、能量 {energy}");
                }
                return true;
            }

            int maxDraws = MaxDrawsWithin(drawers, energy, out var maxSet);
            string handDesc = string.Join(",", drawers.Select(
                c => $"{Entry(c)}:{DrawsOf(Entry(c))}抽{CostOf(c)}费"));
            Logger.Log($"[CharBoss] 华丽猎 AI：凑华丽**凑不出来**（抽牌堆 {drawLeft} 张、能量 {energy}、" +
                       $"华丽收场要 {finaleCost}；手里的抽牌牌 [{handDesc}]；" +
                       $"这手牌在 {energy} 费内最多只能抽 {maxDraws} 张" +
                       $"（{DescribeDrawers(maxSet)}）；" +
                       $"连「抽上来的牌里还有抽牌牌」也算过一遍（连锁）：{(chainTrace.Length > 0 ? chainTrace : "也没有能正好抽空的链")}" +
                       $"，抽牌堆顶上接下来是 [{DescribeUpcoming(pcs, 4)}]）" +
                       "⇒ 本回合杂技/早有准备/后空翻/逃脱计划一律不打");
            if (nearMask != 0)
            {
                var near = new List<CardModel>();
                for (int i = 0; i < drawers.Count; i++)
                    if ((nearMask & (1 << i)) != 0) near.Add(drawers[i]);
                Logger.Log($"[CharBoss] 华丽猎：另有 [{DescribeDrawers(near)}] = {nearDraws} 抽、" +
                           $"{nearCost} 费，但比抽牌堆 {drawLeft} 张**多抽 {nearOver} 张** ⇒ " +
                           "多出来的那一抽会把弃牌堆洗回抽牌堆、抽牌堆反而不为 0 ⇒ 华丽收场打不出来，所以不选");
            }

            failReason = maxDraws <= 0
                ? "这手牌在能量内一张都打不出抽牌效果"
                : $"这手牌在 {energy} 费内最多只能抽 {maxDraws} 张（{DescribeDrawers(maxSet)}）";
            return false;
        }

        // 按「抽得多 → 便宜」的观感顺序真的出牌（同组内顺序不影响结果，只为了让日志好读）
        var picked = new List<CardModel>();
        for (int i = 0; i < drawers.Count; i++)
            if ((bestMask & (1 << i)) != 0) picked.Add(drawers[i]);
        picked = picked
            .OrderByDescending(c => DrawsOf(Entry(c)))
            .ThenBy(CostOf)
            .ToList();

        Logger.Log($"[CharBoss] 华丽猎 AI：凑华丽 ⇒ 选这 {picked.Count} 张 " +
                   $"[{string.Join(",", picked.Select(c => Entry(c)))}]（共 {bestDraws} 抽 / {bestCost} 费，" +
                   $"抽牌堆 {drawLeft} 张 ⇒ 正好抽空，见底后还剩 {energy - bestCost} 费打华丽收场，要 {finaleCost}）");

        foreach (var card in picked)
        {
            int cost = CostOf(card);
            if (!TryAdd(boss, card, ref energy, result, used, "凑华丽：先抽牌")) continue;
            drawLeft = Math.Max(0, drawLeft - PileReduction(Entry(card)));
            Logger.Log($"[CharBoss] 华丽猎 AI：凑华丽 ⇒ 打 {Entry(card)}（净抽掉 {PileReduction(Entry(card))} 张，花费 {cost}）" +
                       $"⇒ 抽牌堆剩 {drawLeft}、能量 {energy}");
        }
        return true;
    }

    // ═══════════════════════════════════════════════════════════════════════
    // ★★★ v0.2.1241（用户 2026-12-14 第二次实测：「4 和 5 也不行，4 的时候杂技都抽上来了啊」）
    //   —— **把「连锁」纳入搜索**（任务 A：旧版只看手里现成的牌，见 ③′ 与 `TryPlanGrandFinaleDraws`）
    //
    // 为什么连锁是**可预知**的、因而是安全的：
    //   · 她的抽牌堆是**同步的固定顺序**（`GrandFinaleSilentScript.DrawOrder` + `BossPiles.OrderDrawPile`），
    //     抽牌本身也走同步牌堆（`BossPiles.DrawWithHooks`）⇒ 「打杂技之后抽到哪 3 张」在本机就能读出来；
    //   · 所以「杂技(3) → 抽到早有准备 → 早有准备(1) = 4」这种链**不是赌博**，是算出来的。
    //   实机日志 mod_log 11:21:01（`抽牌堆 4、手里只有 ACROBATICS`）被判死，其实正是这条链能成的工况。
    //
    // 判据与手牌内组合**完全一致**（硬条件一个字没改）：
    //   · 净减少量之和必须**正好等于**抽牌堆张数（多一张就会洗牌 ⇒ 堆反而不为 0）；
    //   · 总费用 + 华丽收场 0 费 ≤ 本回合能量；
    //   · 深度上限 <see cref="ChainMaxDepth"/>（最多连打 5 张，`MaxDrawsWithin` 的最坏情况也就 4 张）。
    // ═══════════════════════════════════════════════════════════════════════

    /// <summary>连锁搜索的最大深度（最多连打几张抽牌牌）。</summary>
    private const int ChainMaxDepth = 5;

    /// <summary>
    /// 找一条「正好把抽牌堆抽到 0」的**连锁**：允许用「前面那几张抽牌牌会抽上来的牌」。
    ///
    /// 返回按**出牌先后**排好的列表（null = 找不到）。`bestCost` 是总费用，
    /// `trace` 是给日志用的一句话（「6 抽 / 2 费」）。
    /// ⚠ 纯读同步状态（手牌 + 抽牌堆顺序 + 写死的净减少量/费用表）⇒ 联机确定性不变。
    /// </summary>
    private static List<CardModel>? TryFindExactChain(List<CardModel> hand, PlayerCombatState pcs,
        int energy, int finaleCost, int drawLeft, out int bestCost, out string trace)
    {
        bestCost = int.MaxValue;
        trace = string.Empty;
        if (drawLeft <= 0) return null;

        List<CardModel> pile;
        try { pile = pcs.DrawPile.Cards.Where(c => c != null).ToList(); }
        catch { return null; }
        if (pile.Count == 0) return null;

        var start = new List<CardModel>();
        foreach (var c in hand)
        {
            if (c == null) continue;
            if (PileReduction(Entry(c)) <= 0) continue;
            start.Add(c);
        }
        if (start.Count == 0) return null;      // 一张抽牌牌都没有 ⇒ 连锁也无从开始

        List<CardModel>? best = null;
        int bestSoFar = int.MaxValue;
        var path = new List<CardModel>();

        void Dfs(int pos, List<CardModel> avail, int cost, int depth)
        {
            if (depth > ChainMaxDepth) return;
            if (pos == drawLeft)
            {
                if (path.Count > 0 && cost < bestSoFar)
                {
                    bestSoFar = cost;
                    best = new List<CardModel>(path);
                }
                return;
            }

            var tried = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < avail.Count; i++)
            {
                var card = avail[i];
                if (card == null) continue;
                string entry = Entry(card);
                if (!tried.Add(entry)) continue;                  // 同名只试一次（她每种抽屉只有一张）
                int r = PileReduction(entry);
                if (r <= 0) continue;
                if (pos + r > drawLeft) continue;                 // ★ 过抽 ⇒ 会洗牌 ⇒ 这条链无效
                int c2 = cost + CostOf(card);
                if (c2 + finaleCost > energy) continue;           // 抽完就没费打华丽收场了
                if (c2 >= bestSoFar) continue;

                var next = new List<CardModel>(avail);
                next.RemoveAt(i);
                for (int k = pos; k < pos + r && k < pile.Count; k++)
                {
                    var got = pile[k];
                    if (got == null) continue;
                    if (PileReduction(Entry(got)) > 0) next.Add(got);   // 刚抽上来的这几张里也有抽牌牌
                }

                path.Add(card);
                Dfs(pos + r, next, c2, depth + 1);
                path.RemoveAt(path.Count - 1);
            }
        }

        Dfs(0, start, 0, 0);
        if (best == null) return null;

        bestCost = bestSoFar;
        int sum = 0;
        foreach (var c in best) sum += PileReduction(Entry(c));
        trace = $"{sum} 抽 / {bestCost} 费";
        return best;
    }

    /// <summary>抽牌堆顶上接下来几张叫什么（只用于日志，让人一眼看出「连锁里能抽到什么」）。</summary>
    private static string DescribeUpcoming(PlayerCombatState pcs, int n)
    {
        try
        {
            var pile = pcs.DrawPile.Cards;
            var parts = new List<string>();
            for (int i = 0; i < n && i < pile.Count; i++) parts.Add(SafeEntryOf(pile[i]));
            return parts.Count == 0 ? "（空）" : string.Join(",", parts);
        }
        catch { return "?"; }
    }

    // ═══════════════════════════════════════════════════════════════════════
    // ★★★ v0.2.1241：**出牌阶段防漂移**（任务 C）
    //
    // 为什么需要：计划是在**玩家回合**里算的，而她真正出牌是在自己回合开始之后。
    // 这中间只要有一次「抽牌堆张数变了」—— `杂技` 抽 3 张后弃 1 张把后面那张抽牌牌弃掉、
    // `逃脱计划` 往堆顶塞的那张「防御」、洗牌、别人的牌把她的牌弃掉 —— 计划的算术就对不上了：
    // 计划里挂着的【华丽收场】在出牌那一刻 `DrawPile.Count != 0`（原版 `IsPlayable` 为假）。
    // 旧版只在**规划收尾**复核一次（`DropIllegalGrandFinale`），执行期不管 ⇒ 玩家会看到
    // 「意图里挂着华丽收场、实际她一张都不打」。
    //
    // 现在：执行循环里**每打一张牌之前**调一次本方法。判据纯同步（当前抽牌堆张数 + 计划里
    // 还没打的抽牌牌的净减少量），**只重排/摘牌，不 await、不重算整份计划** ⇒ 绝不会卡回合。
    // 摘掉之后剩下的牌照常一张张打完（调用方 `continue`）。
    // ═══════════════════════════════════════════════════════════════════════

    /// <summary>
    /// 执行期复核：计划里的【华丽收场】现在还能不能打（抽牌堆此刻是否为空 / 打完剩下那几张抽牌牌
    /// 是否正好抽空）。不能打就**从计划里摘掉**（意图也跟着消失），并把原因写进日志。
    /// 纯同步、零阻塞。
    /// </summary>
    internal static void PruneUnplayableGrandFinale(CharBossMonster boss, PlayerCombatState pcs,
        List<PlannedPlay> plan)
    {
        try
        {
            if (plan == null || plan.Count == 0) return;

            int finaleIndex = -1;
            for (int i = 0; i < plan.Count; i++)
            {
                var card = plan[i]?.Card;
                if (card == null) continue;
                if (Entry(card) == GrandFinale) { finaleIndex = i; break; }
            }
            if (finaleIndex < 0) return;

            int pile = 0;
            try { pile = pcs.DrawPile.Cards.Count; } catch { return; }
            if (pile == 0) return;                       // 抽牌堆已空 ⇒ 原版条件满足，照打

            // 还没打的抽牌牌，在华丽收场之前会净减少多少张。
            // ⚠ 这里**必须按「计划里写着的那几张」算，不能按「此刻是否在手里」算** ——
            //   连锁里的后几张（例如「杂技 → 抽到早有准备 → 早有准备」）在打出杂技**之前**
            //   当然还不在手里，若按「在不在手里」过滤就会把合法的连锁误判成凑不上、
            //   把真正要打的华丽收场提前摘掉。
            int net = 0;
            var lost = new List<string>();
            var inHand = new HashSet<CardModel>();
            try { foreach (var c in pcs.Hand.Cards) if (c != null) inHand.Add(c); } catch { /* 取不到就按空 */ }
            for (int i = 0; i < finaleIndex && i < plan.Count; i++)
            {
                var card = plan[i]?.Card;
                if (card == null) continue;
                int r = PileReduction(Entry(card));
                if (r <= 0) continue;
                net += r;
                if (!inHand.Contains(card)) lost.Add(Entry(card));    // 只用于日志说明
            }
            if (pile - net == 0) return;                 // 仍然正好抽空 ⇒ 不动它

            plan.RemoveAt(finaleIndex);
            Logger.Log($"[CharBoss] 华丽猎 AI：⚠ 出牌阶段复核 ⇒【华丽收场】**打不出来**" +
                       $"（此刻抽牌堆 {pile} 张，计划里剩下的抽牌牌只能净抽 {net} 张" +
                       $" ⇒ 打完还剩 {Math.Max(0, pile - net)} 张；原版条件要求抽牌堆为空" +
                       (lost.Count > 0 ? $"；已经不在手里：[{string.Join(",", lost)}]" : string.Empty) +
                       "）⇒ **把它从计划里摘掉**，剩下的牌照常打完（不会卡回合）");
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 华丽猎 AI：出牌阶段复核失败（计划保持不变）: " + e.Message);
        }
    }

    // ═══════════════════════════════════════════════════════════════════════
    // ★ v0.2.1238：凑不出时的「保留到下回合」（用户给的补救 a）
    //
    // 为什么必须有这一段：v0.2.1237 判定失败时只写了句「本回合不打抽牌牌（留着）」，
    // 但**一张都没真的打上「保留」** ⇒ 回合结束 `BossPiles.DiscardHandKeepingRetain`
    // 照样把它们丢进弃牌堆，下一回合白重来。于是只有等抽牌堆被「每回合起手白抽 3 张」
    // 慢慢磨到 0~3 的时候才碰巧凑得上 —— 正是用户说的「4~6 不行，0~3 才行」。
    //
    // 保留为什么一定能把 4~6 救回来（算术）：
    //   · 她每回合起手**白抽**（第 1 回合 5 张，之后 3 张，不花能量）；
    //   · 玩家每打出一张攻击牌，「本能反应」让她丢 1 抽 1 —— 抽牌堆也 −1（同样不花能量）；
    //   ⇒ 抽牌堆 6 → 下回合 3、5 → 2、4 → 1，而那时候的空位也从 2 个变成 4 个左右
    //     ⇒ 3 张用**杂技一张（1 费）**就正好抽空，2 张用后空翻/两张 0 费牌，1 张用 0 费牌白送。
    // ═══════════════════════════════════════════════════════════════════════

    /// <summary>她**每回合起手白抽几张**（与 `CharBossMonster.PrepareTurn` 里给华丽猎写死的预算一致）。</summary>
    private static int HandDrawsForTurn(CharBossMonster? boss, int turn)
    {
        // ★★★ v0.2.1287（用户 2026-12-15：「**先回退到抽 3 吧**」）：v0.2.1283 的「佩尔之血 ⇒ 6/4」
        //   整组撤回 ⇒ 回到 **第 1 回合 5 张、之后每回合 3 张**（与 `CharBossMonster.PrepareTurn` 一致）。
        return turn <= 1 ? 5 : 3;
    }

    /// <summary>
    /// 她**第 N 回合的能量**。★ v0.2.1240：**不再在这里写第二份** —— 唯一权威是
    /// <see cref="GrandFinaleSilentScript.EnergyForTurn"/>（基础 2 = 角色 3 − 涅奥祝福 1；
    /// 带刺手甲每回合 +1；烫嘴可可只在第 1 回合 +4 ⇒ 第 1 回合 7、之后 3）。
    /// </summary>
    private static int EnergyForTurn(CharBossMonster? boss, int turn)
        => GrandFinaleSilentScript.EnergyForTurn(boss, turn);

    /// <summary>
    /// ★★ v0.2.1240：**这张牌她要花多少能量** —— 在 <see cref="BossPlanner.CostOf"/> 之上补一条
    /// 「带刺手甲：能力牌耗能 +1」（用户：「带刺手甲…**能力牌的耗能增加 1**，她卡组里只有速行者是能力」）。
    ///
    /// 反编译 `SpikedGauntlets.TryModifyEnergyCostInCombat`：
    /// <code>
    /// if (card.Owner.Creature != Owner.Creature) return false;   // 只碰她自己的牌
    /// if (card.Type != CardType.Power) return false;             // 只碰能力牌
    /// modifiedCost = originalCost + 1m;  return true;
    /// </code>
    /// 它走 `Hook.ModifyEnergyCostInCombat`（遍历所有监听者、**没有 participants 过滤**）⇒ 正常应该
    /// **原版自己就生效**。但同类坑踩过（`BorrowedTimePower` 那条对影子玩家的剧本手牌就没生效，
    /// 见 `BossScriptPlanner` 里 v0.2.1125 的注释），所以这里加一道**幂等**兜底：
    ///
    ///   `max(原版算出来的价, 不含全局修正的价 + 1)`
    ///
    /// · 原版生效了 ⇒ 两个数相等 ⇒ 结果还是 3（**不会变成 4 费**）；
    /// · 原版没生效 ⇒ 补到 3，并在日志里说明是「我们补的」。
    ///
    /// 只影响**她自己的**能力牌（`card.Owner` 必须是她的影子玩家），碰不到真人玩家的任何一张牌。
    /// </summary>
    private static int CostOf(CardModel card)
    {
        int vanilla = BossPlanner.CostOf(card);
        try
        {
            if (card == null) return vanilla;
            if (card.Type != CardType.Power) return vanilla;                    // 她只有速行者是能力牌
            var owner = card.Owner;
            if (owner == null) return vanilla;
            // 只认「她自己的手牌 + 她自己身上的带刺手甲」⇒ 真人玩家的能力牌一点不动
            if (owner.Creature?.Monster is not CharBossMonster) return vanilla;
            if (!PlayerOwnsRelic(owner, "SPIKED_GAUNTLETS")) return vanilla;

            int local = Math.Max(0, card.EnergyCost.GetWithModifiers(CostModifiers.Local));  // 不含全局修正
            int want = local + 1;
            if (vanilla < want && _costLogs++ < 20)
            {
                Logger.Log($"[CharBoss] 带刺手甲：能力牌「{SafeEntryOf(card)}」耗能 +1 ⇒ {local} → {want}" +
                           $"（原版 TryModifyEnergyCostInCombat 对影子玩家没生效，这里按同一语义补上；" +
                           $"本场第 {_costLogs} 次）");
            }
            return Math.Max(vanilla, want);
        }
        catch { return vanilla; }
    }

    /// <summary>这个玩家身上有没有这件遗物（`CostOf` 用；取不到就按没有）。</summary>
    private static bool PlayerOwnsRelic(Player? player, string entry)
    {
        try
        {
            var relics = player?.Relics;
            for (int i = 0; i < (relics?.Count ?? 0); i++)
            {
                string id;
                try { id = relics![i]?.Id.Entry; } catch { continue; }
                if (string.Equals(id, entry, StringComparison.Ordinal)) return true;
            }
        }
        catch { /* 取不到就按没有 */ }
        return false;
    }

    private static string SafeEntryOf(CardModel? card)
    {
        try { return card?.Id.Entry ?? "?"; } catch { return "?"; }
    }

    private static int _costLogs;

    /// <summary>
    /// 本回合凑不出 ⇒ 给手里的抽牌牌**真的打上「保留」**，并算出「下回合能不能凑」写进日志。
    ///
    /// 只保留**下回合真的要用**的那几张（子集搜索选出来的）；下回合也凑不出时一张都不留
    /// —— 否则抽牌牌会一直攒在手里把牌位占死（她每回合还会再白抽 3 张）。
    /// 纯读同步状态（她的手牌 / 抽牌堆 / 弃牌堆顺序都是同步的）⇒ **联机确定性不变**。
    /// </summary>
    private static void HoldDrawCardsForNextTurn(CharBossMonster boss, PlayerCombatState pcs,
        List<CardModel> hand, int drawLeft, int energy, string failReason, HashSet<CardModel> used)
    {
        try
        {
            int turn = 0;
            try { turn = boss.TurnNumber; } catch { turn = 1; }
            int nextTurn = turn + 1;
            int nextEnergy = EnergyForTurn(boss, nextTurn);
            int nextDraws = HandDrawsForTurn(boss, nextTurn);

            // ── 她下回合的起手：保留的牌 + 抽牌堆顶上那 nextDraws 张（顺序确定，纯同步）──
            int take = Math.Min(nextDraws, drawLeft);
            var future = new List<CardModel>();
            try
            {
                var pile = pcs.DrawPile.Cards;
                for (int i = 0; i < take && i < pile.Count; i++) future.Add(pile[i]);
            }
            catch { /* 取不到就当没有 */ }

            // 下回合起手抽完，抽牌堆会剩几张
            int nextPile = Math.Max(0, drawLeft - take);
            bool willReshuffle = take < nextDraws;

            if (willReshuffle)
            {
                // ★ 抽牌堆比下回合的起手抽牌还少 ⇒ 抽空后 `BossPiles.DrawWithHooks` 会把**弃牌堆洗回来**
                //   ⇒ 下回合抽牌堆会回到十几张，保留抽牌牌没有任何意义（反而白占牌位）⇒ 直接不保留。
                int discard = 0;
                try { discard = pcs.DiscardPile.Cards.Count; } catch { /* 取不到就按 0 */ }
                int approx = Math.Max(0, discard - (nextDraws - drawLeft));
                Logger.Log($"[CharBoss] 华丽猎：抽牌堆 {drawLeft}、能量 {energy} ⇒ {failReason} ⇒ 本回合凑不出；" +
                           $"而下回合起手要抽 {nextDraws} 张、抽牌堆只剩 {drawLeft} 张 ⇒ 抽空之后会**洗牌**" +
                           $"（弃牌堆 {discard} 张洗回抽牌堆）⇒ 下回合抽牌堆≈{approx} 张，" +
                           "保留抽牌牌没有意义 ⇒ 抽牌牌照常打（不占牌位），等抽牌堆再被磨下来");
                return;
            }

            var nowDrawers = DrawersIn(hand, used);      // 已经被排进本回合计划的那些不再保留
            var nextHand = new List<CardModel>(nowDrawers);
            foreach (var c in future)
            {
                if (c == null) continue;
                if (PileReduction(Entry(c)) <= 0) continue;
                nextHand.Add(c);
            }

            bool canNext = false;
            List<CardModel> needKeep = new List<CardModel>();
            int nextUseDraws = 0, nextUseCost = 0;
            if (nextPile > 0 && nextHand.Count > 0)
            {
                // 下回合的抽牌牌 = 现在手里的 + 下回合会抽到的（后者留不住，只能算进可行性）
                int mask = BestExactMask(nextHand, nextPile, nextEnergy);
                if (mask != 0)
                {
                    canNext = true;
                    for (int i = 0; i < nextHand.Count; i++)
                    {
                        if ((mask & (1 << i)) == 0) continue;
                        nextUseDraws += PileReduction(Entry(nextHand[i]));
                        nextUseCost += CostOf(nextHand[i]);
                        // 只有现在还握在手里的那些能打「保留」
                        if (nowDrawers.Contains(nextHand[i])) needKeep.Add(nextHand[i]);
                    }
                }
            }
            else if (nextPile <= 0)
            {
                canNext = true;      // 下回合起手就把抽牌堆抽空了 ⇒ 走 ②「抽牌堆为空 ⇒ 直接打」
            }

            Logger.Log($"[CharBoss] 华丽猎：抽牌堆 {drawLeft}、能量 {energy} ⇒ {failReason} ⇒ 本回合凑不出，" +
                       $"下回合能量 {nextEnergy}、起手白抽 {nextDraws} 张（抽牌堆 {drawLeft} ⇒ {nextPile}）");

            if (nextPile <= 0)
            {
                Logger.Log($"[CharBoss] 华丽猎：下回合起手白抽 {take} 张就把抽牌堆抽空了" +
                           " ⇒ 华丽收场（保留在手里）到时候直接打，不用凑");
            }
            else if (canNext)
            {
                string keepDesc = needKeep.Count == 0
                    ? "不用保留（下回合起手会抽到够用的抽牌牌）"
                    : $"改成保留抽牌牌与华丽收场，下回合（能量 {nextEnergy}）再凑：保留 [{DescribeDrawers(needKeep)}]";
                Logger.Log($"[CharBoss] 华丽猎：手里的抽牌牌下回合会变成 [{DescribeDrawers(nextHand)}]" +
                           $" ⇒ **能凑**（{nextUseDraws} 抽 / {nextUseCost} 费，能量 {nextEnergy}）⇒ {keepDesc}");
            }
            else
            {
                Logger.Log($"[CharBoss] 华丽猎：手里的抽牌牌下回合会变成 [{DescribeDrawers(nextHand)}]" +
                           " ⇒ 下回合也凑不出 ⇒ 抽牌牌照常打，不占牌位");
            }

            // ── 真正给「下回合要用的那几张」打上保留（华丽收场本来就已经打过了） ──
            foreach (var card in needKeep)
            {
                EnsureRetain(card);
                Logger.Log($"[CharBoss] 华丽猎：给「{TitleOf(card)}」打上「保留」" +
                           $"（下回合凑华丽要用：净抽掉 {PileReduction(Entry(card))} 张 / {CostOf(card)} 费）");
            }
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 华丽猎：保留抽牌牌到下回合失败（不影响出牌）: " + e.Message);
        }
    }

    /// <summary>手里「能抽牌」的牌（手牌顺序，保证确定性）。<paramref name="used"/> 可为 null。</summary>
    private static List<CardModel> DrawersIn(List<CardModel> hand, HashSet<CardModel>? used)
    {
        var list = new List<CardModel>();
        if (hand == null) return list;
        foreach (var c in hand)
        {
            if (c == null) continue;
            if (used != null && used.Contains(c)) continue;
            if (PileReduction(Entry(c)) <= 0) continue;   // ★ v0.2.1239：逃脱计划净减 0 ⇒ 不算「抽牌牌」
            list.Add(c);
        }
        return list;
    }

    /// <summary>
    /// 在 <paramref name="drawers"/> 里找「总抽数**正好等于** <paramref name="need"/>、总费 ≤ 能量」的最优组合。
    /// 返回位掩码（0 = 没有）。与 <see cref="TryPlanGrandFinaleDraws"/> 用同一套判据，供「下回合可行性」复用。
    /// </summary>
    private static int BestExactMask(List<CardModel> drawers, int need, int energy)
    {
        if (drawers == null || drawers.Count == 0 || need <= 0) return 0;
        if (drawers.Count > 20) return 0;                    // 保险：子集搜索只做小集合

        int bestMask = 0, bestCost = int.MaxValue, bestCount = int.MaxValue;
        for (int mask = 1; mask < (1 << drawers.Count); mask++)
        {
            int cost = 0, draws = 0, count = 0;
            for (int i = 0; i < drawers.Count; i++)
            {
                if ((mask & (1 << i)) == 0) continue;
                cost += CostOf(drawers[i]);
                draws += PileReduction(Entry(drawers[i]));   // ★ v0.2.1239：净减少（逃脱计划 = 0）
                count++;
            }
            if (draws != need) continue;
            if (cost > energy) continue;
            bool better = cost < bestCost || (cost == bestCost && count < bestCount);
            if (!better) continue;
            bestMask = mask; bestCost = cost; bestCount = count;
        }
        return bestMask;
    }

    /// <summary>这组抽牌牌在给定能量内**最多能抽几张**（纯算术，给日志里的「最多只能抽 N 张」用）。</summary>
    private static int MaxDrawsWithin(List<CardModel> drawers, int energy, out List<CardModel> bestSet)
    {
        bestSet = new List<CardModel>();
        if (drawers == null || drawers.Count == 0 || drawers.Count > 20) return 0;

        int bestDraws = 0, bestCost = int.MaxValue;
        for (int mask = 1; mask < (1 << drawers.Count); mask++)
        {
            int cost = 0, draws = 0;
            var set = new List<CardModel>();
            for (int i = 0; i < drawers.Count; i++)
            {
                if ((mask & (1 << i)) == 0) continue;
                cost += CostOf(drawers[i]);
                draws += PileReduction(Entry(drawers[i]));   // ★ v0.2.1239：净减少（逃脱计划 = 0）
                set.Add(drawers[i]);
            }
            if (cost > energy) continue;
            bool better = draws > bestDraws || (draws == bestDraws && cost < bestCost);
            if (!better) continue;
            bestDraws = draws; bestCost = cost; bestSet = set;
        }
        return bestDraws;
    }

    /// <summary>把一组抽牌牌写成「杂技(净3抽/1费)」这种人话（★ v0.2.1239：写的是**净减少**，逃脱计划是 0）。</summary>
    private static string DescribeDrawers(List<CardModel>? cards)
    {
        if (cards == null || cards.Count == 0) return "（没有抽牌牌）";
        var parts = new List<string>();
        foreach (var c in cards.OrderByDescending(x => DrawsOf(Entry(x))).ThenBy(CostOf))
            parts.Add($"{TitleOf(c)}(净{PileReduction(Entry(c))}抽/{CostOf(c)}费)");
        return string.Join("+", parts);
    }

    /// <summary>把一张牌加进计划（顺手扣能量、记攻击目标与意图）。打不起 / 没目标就返回 false。</summary>
    private static bool TryAdd(CharBossMonster boss, CardModel card, ref int energy,
        List<PlannedPlay> result, HashSet<CardModel> used, string why)
    {
        try
        {
            int cost = CostOf(card);
            if (cost > energy) return false;
            var target = BossPlanner.ChooseTarget(boss, card);
            if (target == null) return false;

            var intents = BossIntentBuilder.IntentsFor(card, target, 0, 0, stanceMul: 1);
            result.Add(new PlannedPlay
            {
                Card = card,
                Target = target,
                Cost = cost,
                StarCost = BossPlanner.StarCostOf(card),
                Intents = intents,
                GeneratedShivs = BossIntentBuilder.ShivsFrom(card),
                StanceMul = 1,
            });
            used.Add(card);
            energy -= cost;
            Logger.Log($"[CharBoss] 华丽猎 AI：{why} ⇒ 打 {Entry(card)}（{cost} 费，剩 {energy}，" +
                       $"目标 {Name(target)}）");
            return true;
        }
        catch (Exception e)
        {
            Logger.Log($"[CharBoss] 华丽猎 AI：{Entry(card)} 加进计划失败: {e.Message}");
            return false;
        }
    }

    /// <summary>
    /// 她本场**真的抽到过几张**（谋杀加伤用，用户 2026-12-03 第 5 条：「谋杀的伤害计算她的所有抽牌」）。
    ///
    /// 口径 = 战斗历史里 `CardDrawnEntry.Actor == 她的生物` 的**条数**（本场累计，不分回合）。
    /// 为什么读历史而不是自己记账：她的抽牌有三个来源 ——
    ///   ① 回合起手（`BossPiles.DrawWithHooks` 补了历史条目）；
    ///   ② 「本能反应」抽的那 1 张（同上）；
    ///   ③ 她自己的牌（杂技 / 早有准备 / 后空翻 / 逃脱计划 / 投掷匕首）走原版抽牌，历史里本来就有。
    /// 三处都会写历史 ⇒ 读历史就是「所有抽牌」。
    /// </summary>
    private static int CountHerDraws(CharBossMonster boss)
    {
        try
        {
            var combat = boss.CombatState;
            var her = boss.Creature;
            if (combat == null || her == null) return 0;

            int n = 0;
            foreach (var e in MegaCrit.Sts2.Core.Combat.CombatManager.Instance.History.Entries)
            {
                if (e is MegaCrit.Sts2.Core.Combat.History.Entries.CardDrawnEntry d && d.Actor == her) n++;
            }
            return n;
        }
        catch { return 0; }
    }

    private static List<PlannedPlay> Finish(CharBossMonster boss, List<PlannedPlay> result)
    {
        try
        {
            foreach (var play in result)
            {
                if (Entry(play.Card) != "MURDER") continue;
                int drawn = CountHerDraws(boss);
                // ★★ v0.2.1067（用户截图实测：「这谋杀的伤害怎么这么离谱，她也就抽了十几张，怎么就 30+ 伤害了」）：
                //   **不要再往 `CalculationBase` 里写总伤害** —— 那是**双重计数**。
                //   反编译 `Murder` 的两个变量：
                //     · `CalculationBaseVar(1)`、`ExtraDamageVar(1)`；
                //     · `CalculatedDamage = CalculationBase + ExtraDamage × 倍率`，
                //       倍率 = 战斗历史里 `CardDrawnEntry.Actor == 她` 的条数（`CalculatedVar.Calculate`）。
                //   也就是说**原版公式本身已经在按她抽到的张数加伤了**，而她的每一次抽牌
                //   （回合起手 / 本能反应 / 她自己牌抽的）都由 `BossPiles.FireDrawn` 写进了战斗历史
                //   （`CardDrawnEntry.Actor = card.Owner.Creature` = 她的生物，反编译核对过）。
                //   以前这里写 `CalculationBase = 1 + drawn` ⇒ 实伤 = (1+drawn) + 1×drawn = 1 + 2×drawn
                //   （抽 18 张 ⇒ 37 点，正是用户那张截图上的数字）。现在只**记账打日志**，数值交给原版公式：
                //   伤害 = 1 + 她本场抽到的张数（谋杀+ 只降 1 费，不改伤害公式）。
                Logger.Log($"[CharBoss] 华丽猎 AI：谋杀按她本场真实抽到的 {drawn} 张 ⇒ 伤害 {1 + drawn}" +
                           "（原版公式 CalculationBase(1) + ExtraDamage(1) × 抽牌数，**不再重复写进 CalculationBase**）");
            }
        }
        catch { /* 纯数值，失败不影响出牌 */ }

        // ★ 2026-12-03（用户：「计划妥当会抽 1，应该把它会抽的牌提前显示出来」）：
        //   把「这一手打完会抽到哪几张」提前算好（她的抽牌堆顺序是确定的），交给手牌栏多画几张。
        NotePeek(boss, result);

        // ★ v0.2.1066（用户 2026-12-03）：手牌里那些「她会打出、但不在本回合计划里」的牌也要画意图：
        //   奇巧/Sly 攻击牌（翻越撑击 / 连续反弹 / 铭记死亡 —— 被「本能反应」丢掉就会自动打出）
        //   与「这一手会抽到的牌」。都进 `HollowPlays`（**不发布进原版意图表** ⇒ 薄荷尖塔不统计）。
        NoteHollowPlays(boss, result);

        Logger.Log($"[CharBoss] 华丽猎 AI 计划 {result.Count} 张：" +
                   $"[{string.Join(",", result.Select(p => Entry(p.Card)))}]");
        return result;
    }

    // ── 「虚意图」：会打出去但不在本回合计划里的牌（只画给人看，不进原版意图表） ──────────

    /// <summary>
    /// 她手里那些「**一被丢弃就会自动打出**」的攻击牌（奇巧 / `CardKeyword.Sly`）。
    /// 用户 2026-12-03：「翻越撑击、连续反弹、铭记死亡在手牌内就要显示其攻击意图」——
    /// 因为「本能反应」按丢弃优先级丢牌，这 3 张的优先级是 98 / 99 / 100（最先被丢），
    /// 玩家只要再打一张攻击牌，它们就会被丢掉并**自动打出**，那份伤害玩家必须能提前看见。
    /// </summary>
    private static readonly string[] SlyAttackOrder = { "FLICK_FLACK", "RICOCHET", "MEMENTO_MORI" };

    /// <summary>每只 Boss 已经打过「虚意图」日志的 key（同内容不重复打）。</summary>
    private static readonly Dictionary<CharBossMonster, string> LastHollowLine = new();

    /// <summary>
    /// 重填 <see cref="CharBossMonster.HollowPlays"/>（本回合的「虚意图」），来源两个：
    ///   ① 手里的**奇巧攻击牌**（翻越撑击 / 连续反弹 / 铭记死亡），且本回合计划里没有它；
    ///   ② 这一手**会抽到的牌**（预览暗卡 —— 例如逃脱计划会抽到偏折，偏折的格挡/伤害也该看见）。
    ///
    /// 口径（用户 2026-12-03）：「如果没有费并且本回合不会出，显示的意图应该是**虚的**
    /// （类似抉择储第一回合天际钻头的意图，显示伤害但不被薄荷尖塔计算）」。
    /// ⇒ 压淡由 `HollowIntent` 负责；「不被薄荷尖塔计算」由「**不进 Plan / DisplayPlays**」天然保证
    ///   （`PublishVanillaIntents` 只发那两份）。
    /// </summary>
    private static void NoteHollowPlays(CharBossMonster boss, List<PlannedPlay> plan)
    {
        try
        {
            boss.HollowPlays.Clear();

            var hand = boss.Shadow?.PlayerCombatState?.Hand.Cards;
            if (hand == null) return;

            var planned = new HashSet<CardModel>();
            foreach (var play in plan)
                if (play?.Card != null) planned.Add(play.Card);

            var made = new List<string>();

            // ① 奇巧攻击牌：不在本回合计划里 ⇒ 虚意图
            foreach (var entry in SlyAttackOrder)
            {
                CardModel? card = null;
                foreach (var c in hand)
                {
                    if (c == null) continue;
                    if (planned.Contains(c)) continue;
                    if (Entry(c) != entry) continue;
                    card = c;
                    break;
                }
                if (card == null) continue;
                if (AddHollow(boss, card)) made.Add(entry);
            }

            // ② 这一手会抽到的牌（`NotePeek` 刚算好的那份）
            if (Peeked.TryGetValue(boss, out var peeked))
            {
                foreach (var card in peeked)
                {
                    if (card == null) continue;
                    // 已经真的抽上来了（在手牌里）⇒ 它由手牌那条路显示，不要再当预览画一遍
                    bool inHand = false;
                    foreach (var c in hand)
                        if (ReferenceEquals(c, card)) { inHand = true; break; }
                    if (inHand) continue;
                    if (AddHollow(boss, card)) made.Add(Entry(card) + "(会抽到)");
                }
            }

            string line = made.Count == 0 ? "（无）" : $"[{string.Join(",", made)}]";
            if (LastHollowLine.TryGetValue(boss, out var prev) && string.Equals(prev, line, StringComparison.Ordinal))
                return;
            LastHollowLine[boss] = line;
            Logger.Log($"[CharBoss] 华丽猎：本回合的「虚意图」= {line}" +
                       "（画在手牌栏里、压淡；**不进原版意图表** ⇒ 薄荷尖塔不统计）");
        }
        catch (Exception e) { Logger.Log("[CharBoss] 华丽猎：算虚意图失败（不影响出牌）: " + e.Message); }
    }

    /// <summary>给一张牌造「虚意图」并登记进 <see cref="CharBossMonster.HollowPlays"/>（造不出来返回 false）。</summary>
    private static bool AddHollow(CharBossMonster boss, CardModel card)
    {
        try
        {
            var target = BossPlanner.ChooseTarget(boss, card);
            if (target == null) return false;

            var intents = BossIntentBuilder.IntentsFor(card, target, 0, 0, stanceMul: 1);
            if (intents == null || intents.Count == 0) return false;

            // ★★ v0.2.1254（用户）：「华丽收场这类**非奇巧**攻击牌，在**不会出的时候**不要显示伤害预览
            //   （哪怕是虚的）」—— 最典型：她这一手会抽到的【华丽收场】，而此刻抽牌堆 ≠ 0
            //   ⇒ 那张牌根本打不出来（原版 `GrandFinale.IsPlayable` = 抽牌堆为空），
            //   可虚意图里照样挂着「60 点伤害」，玩家按这个数算血量就会被骗。
            //   ⇒ 打不出来的攻击牌：**保留意图图标与牌面说明，只把数字抹掉**
            //   （见 `RawAttackIntent(hideNumber)`）。
            //   ⚠ **只动非奇巧牌**：奇巧（Sly）被丢弃时会自动打出，另有机制，一个字节都不动。
            bool hideNumber = AttackWontBePlayable(card);
            if (hideNumber) intents = HideAttackNumbers(intents);

            foreach (var existing in boss.HollowPlays)
                if (ReferenceEquals(existing.Card, card)) return false;      // 同一张牌只画一份

            boss.HollowPlays.Add(new PlannedPlay
            {
                Card = card,
                Target = target,
                Cost = 0,
                StarCost = 0,
                Intents = intents,
                GeneratedShivs = BossIntentBuilder.ShivsFrom(card),
                DimWhenShown = true,          // 牌面压暗（本回合不会由她主动打出）
                HollowIntent = true,          // 意图行压淡（「虚的」）
            });
            if (hideNumber && _hideNumberLogs++ < 20)
            {
                Logger.Log($"[CharBoss] 华丽猎：虚意图里的【{Entry(card)}】**现在打不出来**" +
                           "（原版 CanPlay=False）⇒ 只画攻击图标、**不显示伤害数字**" +
                           "（只针对非奇巧攻击牌；奇巧不动）");
            }
            return true;
        }
        catch (Exception e)
        {
            Logger.Log($"[CharBoss] 华丽猎：{Entry(card)} 的虚意图算不出来: " + e.Message);
            return false;
        }
    }

    /// <summary>「不显示数字」这条日志的限流计数（v0.2.1254）。</summary>
    private static int _hideNumberLogs;

    /// <summary>
    /// 这张牌**现在打不出来**吗？—— 只对「**非奇巧**的攻击牌」回答 true（v0.2.1254）。
    ///
    /// 判据一律用**原版**的 `CardModel.CanPlay()`（`GrandFinale.IsPlayable` 就是「抽牌堆为空」），
    /// 不自己另写一套 —— 这样「被 `PruneUnplayableGrandFinale` / `DropIllegalGrandFinale` 摘掉」
    /// 与「虚意图里那张打不出来」说的是同一件事（同一时刻、同一判据）。
    /// </summary>
    private static bool AttackWontBePlayable(CardModel? card)
    {
        try
        {
            if (card == null) return false;
            if (card.Type != MegaCrit.Sts2.Core.Entities.Cards.CardType.Attack) return false;
            // 奇巧（Sly）：被丢弃会自动打出，另有机制 ⇒ 一个字节都不动
            try
            {
                if (card.IsSlyThisTurn) return false;
                if (card.Keywords != null &&
                    card.Keywords.Contains(MegaCrit.Sts2.Core.Entities.Cards.CardKeyword.Sly)) return false;
            }
            catch { /* 读不到就按「不是奇巧」处理 */ }
            return !card.CanPlay();
        }
        catch { return false; }
    }

    /// <summary>把一组意图里的**攻击意图**换成「只画图标、不显示数字」的那一版（其它意图原样保留）。</summary>
    private static List<MegaCrit.Sts2.Core.MonsterMoves.Intents.AbstractIntent> HideAttackNumbers(
        List<MegaCrit.Sts2.Core.MonsterMoves.Intents.AbstractIntent> intents)
    {
        var masked = new List<MegaCrit.Sts2.Core.MonsterMoves.Intents.AbstractIntent>(intents.Count);
        foreach (var intent in intents)
        {
            if (intent is MegaCrit.Sts2.Core.MonsterMoves.Intents.AttackIntent)
                masked.Add(new RawAttackIntent(0, hideNumber: true));
            else
                masked.Add(intent);
        }
        return masked;
    }

    // ── 「会抽到哪几张」的预览（只给 UI 用） ───────────────────────────

    private static readonly Dictionary<CharBossMonster, List<CardModel>> Peeked = new();

    /// <summary>这一手按计划打完后会**抽到**的牌（顺序 = 抽牌堆顶往下）。</summary>
    internal static List<CardModel> PeekedCards(CharBossMonster? boss)
    {
        if (boss == null) return new List<CardModel>();
        try { return Peeked.TryGetValue(boss, out var list) ? list : new List<CardModel>(); }
        catch { return new List<CardModel>(); }
    }

    private static void NotePeek(CharBossMonster boss, List<PlannedPlay> plays)
    {
        try
        {
            var pile = boss.Shadow?.PlayerCombatState?.DrawPile?.Cards;
            var peeked = new List<CardModel>();
            if (pile != null)
            {
                int cursor = 0;
                foreach (var play in plays)
                {
                    int n = DrawsOf(Entry(play.Card));
                    for (int i = 0; i < n; i++)
                    {
                        if (cursor >= pile.Count) break;
                        peeked.Add(pile[cursor++]);
                    }
                }
            }
            Peeked[boss] = peeked;

            // ★ v0.2.1065：**每手都打一行**（含「这一手没有抽牌牌」），否则日志里没法确认这条预览
            //   到底跑没跑 —— v0.2.1064 实机那几场全在第 1 回合（计划固定是速行者+→背刺，抽 0 张），
            //   于是「这一手会抽到」这一行一条都没出现，看着像没实现。
            //   同一只手重规划（本能反应每触发一次就重算一遍）时内容往往完全一样 ⇒ 内容没变就不重复打。
            string line = peeked.Count > 0
                ? $"华丽猎 AI：这一手会抽到 {peeked.Count} 张 " +
                  $"[{string.Join(",", peeked.Select(c => Entry(c)))}]（提前显示在手牌栏里）"
                : "华丽猎 AI：这一手的计划里没有抽牌牌 ⇒ 手牌栏不追加预览暗卡";
            if (LastPeekLine.TryGetValue(boss, out var prev) && string.Equals(prev, line, StringComparison.Ordinal))
                return;
            LastPeekLine[boss] = line;
            Logger.Log("[CharBoss] " + line);
        }
        catch (Exception e) { Logger.Log("[CharBoss] 华丽猎 AI：预览抽牌失败: " + e.Message); }
    }

    /// <summary>每只 Boss 上一次打过的预览行（内容相同就不重复打，见 <see cref="NotePeek"/>）。</summary>
    private static readonly Dictionary<CharBossMonster, string> LastPeekLine = new();

    /// <summary>
    /// 她本场**真的抽到过几张**（谋杀加伤用）。
    /// 现在她走真抽牌：每回合起手抽到的张数由 `CharBossMonster` 那边记账（见 `NoteTurnDraw`），
    /// 「本能反应」每抽一张也记一笔（见 `Powers.InstinctReactionPower`）。
    /// </summary>
    private static readonly Dictionary<CharBossMonster, int> DrawnCount = new();

    internal static int DrawnSoFar(CharBossMonster boss)
    {
        try { return DrawnCount.TryGetValue(boss, out var n) ? n : 0; }
        catch { return 0; }
    }

    internal static void NoteDrawn(CharBossMonster? boss, int count)
    {
        if (boss == null || count <= 0) return;
        try
        {
            DrawnCount.TryGetValue(boss, out var n);
            DrawnCount[boss] = n + count;
        }
        catch { /* 忽略 */ }
    }

    internal static void Reset(CharBossMonster? boss)
    {
        if (boss == null) return;
        try { DrawnCount.Remove(boss); } catch { /* 忽略 */ }
    }

    /// <summary>给她手里的一张牌打上「保留」（没打出去就留在手里）。幂等。</summary>
    private static void EnsureRetain(CardModel card)
    {
        try
        {
            if (card.Keywords != null && card.Keywords.Contains(CardKeyword.Retain)) return;
            MegaCrit.Sts2.Core.Commands.CardCmd.ApplyKeyword(card, CardKeyword.Retain);
            Logger.Log($"[CharBoss] 华丽猎：给「{TitleOf(card)}」打上「保留」（没打出去就留在手里）");
        }
        catch (Exception e) { Logger.Log("[CharBoss] 华丽猎：加「保留」失败: " + e.Message); }
    }

    // ── ★★★ v0.2.1255：**`HoldDrawCardsWhilePileLow` 已整段删除**（原来「抽牌堆 ≤ 16 张 ⇒ 手里那
    //    五张抽牌牌一律打上「保留」」）。用户 2026-12-14：「**后空翻和杂技为什么有保留？**……
    //    肯定有不用给它们保留就能保证一定能华出来的方案」⇒ 抽牌牌不再无条件留手；
    //    只有 `HoldDrawCardsForNextTurn` 里「下回合真的要用得上的那几张」（子集搜索选出来的）
    //    才会被 `EnsureRetain`（华丽收场自己仍然一直被保留，见 `Plan` 开头那一行）。
    //    模拟验收见 `.tmp\sly-v1255-sim.py`。

    /// <summary>
    /// ★★★ v0.2.1255（图 5）：**华丽收场在抽牌堆里**时也允许走「凑华丽」——
    /// 前提是它就在这 <paramref name="drawLeft"/> 张里，而「正好把抽牌堆抽到 0」必然把它抽到手里。
    /// 只在 `drawLeft ≤ 窗口上限（0~6）` 时返回（窗口没被放宽）。
    /// 纯读同步状态（抽牌堆内容 + 张数）⇒ 联机确定性不变。
    /// </summary>
    private static CardModel? FindGrandFinaleInDrawPile(PlayerCombatState pcs, int drawLeft)
    {
        try
        {
            if (pcs == null || drawLeft <= 0) return null;
            if (drawLeft > FinaleWindowMax) return null;   // 与 ③′ 同一个窗口（0~6）
            var cards = pcs.DrawPile.Cards;
            for (int i = 0; i < cards.Count; i++)
            {
                var c = cards[i];
                if (c == null) continue;
                if (Entry(c) == GrandFinale) return c;
            }
        }
        catch { /* 取不到就按「不在抽牌堆里」 */ }
        return null;
    }

    /// <summary>抽牌堆里某张牌现在排第几位（只用于日志；取不到给 -1）。</summary>
    private static int PileIndexInDrawPile(PlayerCombatState pcs, CardModel? card)
    {
        try
        {
            if (pcs == null || card == null) return -1;
            var cards = pcs.DrawPile.Cards;
            for (int i = 0; i < cards.Count; i++)
                if (ReferenceEquals(cards[i], card)) return i;
        }
        catch { /* 纯日志 */ }
        return -1;
    }

    private static CardModel? FindInHand(List<CardModel> hand, string entry)
    {
        foreach (var card in hand)
        {
            if (card != null && Entry(card) == entry) return card;
        }
        return null;
    }

    private static string Entry(CardModel? card)
    {
        try { return card?.Id.Entry ?? "?"; } catch { return "?"; }
    }

    /// <summary>牌的中文名（拿不到就回退成 entry）—— 日志里写成【华丽收场】这种可读形式。</summary>
    private static string TitleOf(CardModel? card)
    {
        try
        {
            var title = card?.Title;
            if (!string.IsNullOrEmpty(title)) return title!;
        }
        catch { /* 忽略 */ }
        return Entry(card);
    }

    /// <summary>
    /// 计划里那些「会抽牌」的牌（给「抽牌堆 5 ⇒ 先打[后空翻(2抽/1费)+杂技(3抽/1费)]抽 5 张
    /// ⇒ 抽牌堆 0 ⇒ 打【华丽收场】」这行日志用）。★ v0.2.1238：改成返回牌本身，
    /// 这样同一条日志能同时写出「抽几张 / 几费」（用户口径要求日志里能看到算术）。
    /// </summary>
    private static List<CardModel> DrawersInPlan(List<PlannedPlay> result)
    {
        var cards = new List<CardModel>();
        try
        {
            foreach (var play in result)
            {
                if (play?.Card == null) continue;
                if (DrawsOf(Entry(play.Card)) <= 0) continue;
                cards.Add(play.Card);
            }
        }
        catch { /* 纯日志 */ }
        return cards;
    }

    private static string Name(MegaCrit.Sts2.Core.Entities.Creatures.Creature? c)
    {
        try { return c?.Name ?? "?"; } catch { return "?"; }
    }
}
