using System;
using System.Collections.Generic;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Cards;
using MegaCrit.Sts2.Core.Models.Relics;
using CharacterBosses.Relics;

namespace CharacterBosses.Core;

/// <summary>
/// 三层静默猎手**第三套设计「华丽猎」**（Key `SILENT_GRAND_FINALE`）。
///
/// ★ 2026-12-03 **重做**（用户口径，逐字见 `docs/plans/silent-grand-finale-rework.md`）：
///   从「剧本 Boss」改成**真牌堆 Boss** —— 她有真的抽牌堆 / 手牌 / 弃牌堆（玩家可以点开看），
///   每回合真抽、真丢、真打；特殊效果换成「本能反应」，出牌 AI 见 <see cref="GrandFinaleSilentBrain"/>。
///
///   所以这个文件现在**只负责数据**：
///     · <see cref="Deck"/>：卡组（顺序 = 每次洗牌后洗进抽牌堆的顺序）；
///     · <see cref="DrawOrder"/>：上面那份顺序的 entry 表（给 `BossPiles.OrderDrawPile` 用）；
///     · <see cref="DiscardPriority"/>：被「本能反应」丢弃的优先级（0 = 一定不丢，100 = 最先丢）；
///     · <see cref="Relics"/>：7 件遗物（水银沙漏已换成**锚**）。
///   旧的 10 回合剧本（`Build()`）已整段删除 —— 她现在不用剧本。
/// </summary>
public static class GrandFinaleSilentScript
{
    /// <summary>
    /// 卡组 —— ★★★ v0.2.1296：**削弱到 28 张 = 3 固定 + 18 中间 + 7 尾段**（用户 2026-12-15 口述，
    /// 顺序逐字照抄）。
    ///
    /// 为什么加牌：用户「该削弱华丽猎了……（目前华丽收场的频率太高了）」。她每回合照旧抽 3、
    /// 但牌组从 23 → 28（中间塞了 3 张防御 + 预判 + 闪躲翻滚 这些「净 0」的牌）
    /// ⇒ 抽牌堆要磨更久才到 0~6 ⇒ 华丽收场的**落地/场 4.43 → 3.62**（-18%），
    /// 而「抽牌堆 ≤6 一定华得出来」**仍然是 100.00%**（`.tmp/sly-v1316-28cards.out.txt`）。
    ///
    /// ⚠ 数进来的只有「第一回合之后还在牌库里的」那些：速行者是能力牌（打完就离场）、
    ///   背刺是消耗牌 —— 它们第一回合打完就不在了，之后洗牌不会再有它们（用户明确说过）。
    ///   `Deck` 里当然还要有它们，否则第一回合根本抽不到。
    ///
    /// 新牌卡面（`docs/plans/cards-silent.md`）：预判 `Anticipate` 0 费「本回合 +2 敏捷」、
    /// 闪躲翻滚 `DodgeAndRoll` 1 费「4 格挡 + 下回合 4 格挡」—— 两张都**不抽牌**（净 0）
    /// ⇒ 不会把凑华丽的算术打乱，纯粹是「更慢磨到窗口」。
    /// </summary>
    public static List<Type> Deck() => new()
    {
        // ── 固定 3 张（下标 0~2，用户要求不动）──
        typeof(Speedster),        // 1  速行者+（升级版，见 AscensionUpgrades/UpgradedEntries）
        typeof(Backstab),         // 2  背刺（消耗）
        typeof(GrandFinale),      // 3  华丽收场（附魔王室认证）
        // ── 中间 18 张（★ v0.2.1296 全部按用户给的顺序重排 / 补牌）──
        typeof(FlickFlack),       // 4  翻越撑击
        typeof(Blur),             // 5  残影
        typeof(Deflect),          // 6  偏折
        typeof(StrikeSilent),     // 7  打击
        typeof(DefendSilent),     // 8  防御
        typeof(Ricochet),         // 9  连续反弹
        typeof(DefendSilent),     // 10 防御
        typeof(Neutralize),       // 11 中和
        typeof(Murder),           // 12 谋杀（★ v0.2.1246：**默认未升级** = 3 费，进阶 9 才升级）
        typeof(StrikeSilent),     // 13 打击
        typeof(DefendSilent),     // 14 防御
        typeof(Anticipate),       // 15 预判（★ v0.2.1296 新加：0 费，本回合 +2 敏捷，不抽牌）
        typeof(DodgeAndRoll),     // 16 闪躲翻滚（★ v0.2.1296 新加：1 费，4 格挡 + 下回合 4 格挡）
        typeof(MementoMori),      // 17 铭记死亡
        typeof(Untouchable),      // 18 触不可及
        typeof(SuckerPunch),      // 19 突然一拳
        typeof(LegSweep),         // 20 扫腿
        typeof(DefendSilent),     // 21 防御
        // ── 尾段 7 张（下标 21~27，用户要求不动）──
        typeof(Acrobatics),       // 22 杂技
        typeof(Backflip),         // 23 后空翻
        typeof(DaggerThrow),      // 24 投掷匕首
        typeof(Expertise),        // 25 独门技术（v0.2.1295 起：尾段那一格，净 2）
        typeof(DefendSilent),     // 26 防御
        typeof(Prepared),         // 27 早有准备
        typeof(EscapePlan),       // 28 逃脱计划
    };

    /// <summary>天生就是**升级版**的牌（速行者+）。</summary>
    public static List<Type> UpgradedEntries() => new() { typeof(Speedster) };

    /// <summary>
    /// ★★★ v0.2.1245：`DrawOrder()` 的**最后多少格算「尾段模板」** —— 每回合重排时会被钉在
    /// **当前抽牌堆的最底部**（见 `BossPiles.OrderDrawPile` 的 `tailCount`）。
    ///
    /// 取值 = **7**：v0.2.1245 的尾段正好是 **7 张**（下标 16~22 = 4 张抽牌牌 + 防御×2 + 逃脱计划），
    /// 而 P=6 那一格的手牌窗口是「下标 14/15/16」= 两张补位垃圾 + 杂技 ⇒ 窗口只碰得到 14~22；
    /// 把最后 7 格钉住就够 P=1~6 逐格成立。
    ///
    /// 为什么从 9 改成 7：旧表的下标 14/15 是「打击 ×2」（纯垃圾），钉 9 格等于多钉两张垃圾 ——
    /// **整场模拟里 7 格与 9 格结果完全相同**（99.9% / 99.9%，两个种子，见
    /// `.tmp\sly-v1245-order.py sim`），所以按用户口径「尾 7 张」取 7，语义也更干净。
    ///
    /// 为什么不能再小（6 及以下）：P=6 的手牌窗口含下标 14/15/16，模板缺了 16 那一格（杂技）就废了。
    /// 为什么不能再大：多钉只会把 P=7/8 一起钉住（那两格数学上覆盖不全），没有收益。
    /// </summary>
    public const int TailTemplateCount = 7;

    /// <summary>
    /// ★★★ v0.2.1243：**抽牌堆剩多少张以内，那五张抽牌牌就只当「凑华丽的零件」** ——
    /// 不打（除非这一手正好能用它们把堆抽到 0）、不丢（丢弃优先级 0）、回合结束也不弃（打「保留」）。
    ///
    /// 依据（`.tmp\sly-grandfinale-feasibility.py` 的**表 12**，200 条随机节奏 × 14 回合）：
    ///   区间 8（= 旧口径）→ 91.7%；12 → 92.8%；**16 → 99.8%**；17 以上 → 99.9%（收益饱和）。
    ///   取 **16** 而不是 17/99：16 = 卡组 23 张里「剩下的牌已经不够再洗出一轮」的界线，
    ///   而且 16 是**刚好越过 95% 验收线**的最小值（15 → 97.3%，14 → 94.2% 掉线），
    ///   留一档余量比取饱和值更像「有代价的取舍」而不是「永远不打」。
    /// 代价：抽牌堆还长的时候她照常把它们当普通牌打（抽牌/格挡/伤害），所以前中期手感不变。
    /// </summary>
    public const int DrawCardProtectPileMax = 16;

    /// <summary>
    /// 洗牌后洗进抽牌堆的顺序（= <see cref="Deck"/> 的 entry 表）。
    /// `BossPiles.OrderDrawPile` 按**「entry + 第几次出现」逐张消费**这张表 ⇒ 表里重复的牌
    /// （`STRIKE_SILENT` 在第 7 / 11 格、`DEFEND_SILENT` 在第 19 / 20 格）会**各自落在自己的格子**上，
    /// 23 张可逐位对上。
    ///   ⚠ ★★★ v0.2.1246：旧写法是「按 entry 建 rank 字典（只记第一次出现）+ 稳定排序」，
    ///     两张打击会拿到同一个 rank、被排到**相邻两格** ⇒ 整串顺序与这张表错位一格
    ///     （用户：「目前她抽牌堆牌的顺序似乎和我刚刚给你的不完全一样（比如 **2 张打击放在一起了**）」）。
    ///     根因与修法见 `BossPiles.OrderDrawPile` 方法体开头那段注释。
    ///
    /// ══════════════════════════════════════════════════════════════════════════════
    /// ★★★ v0.2.1245（用户 2026-12-14 口径，逐字）：**「改一下部分牌序，目前这个第一回合压力太大了」**
    ///   —— 前三张不变（速行者+ / 背刺 / 华丽收场），中段换成
    ///   「生存者、翻越撑击、残影、偏折、打击、连续反弹、中和、谋杀、打击、铭记死亡、突然一拳」，
    ///   后面凑华丽的那几张改成「杂技、后空翻、投掷匕首、逃脱计划、防御、防御、早有准备」。
    ///   **目的只有一个：第 1 回合的起手 7 张从「铭记死亡 / 翻越撑击 / 连续反弹 / 触不可及」
    ///   换成「生存者 / 翻越撑击 / 残影 / 偏折」** ⇒ 第 1 回合从「5 段意图、≈30 点伤害」降到
    ///   「6 段意图、≈18 点伤害 + ≈17 点格挡」（`.tmp\sly-v1245-order.py turn1`）。
    ///
    ///   **为什么尾 7 又微调了 3 格（用户原顺序会破）** —— 数学，不是口味：
    ///     · 抽牌**只从堆顶抽** ⇒ 抽牌堆剩 P 张时，本回合起手 3 张**只能是**这张表里
    ///       下标 (20−P, 21−P, 22−P) 那三张（P=1 ⇒ 下标 19/20/21；P=2 ⇒ 18/19/20）；
    ///     · 用户原尾 7 = `ACRO, BACKFLIP, DAGGER, ESCAPE, DEF, DEF, PREP`：
    ///         P=1 手牌 = 下标 19/20/21 = 「逃脱计划(净0) + 防御 + 防御」⇒ 一张降堆的都没有
    ///         P=2 手牌 = 下标 18/19/20 = 「投掷匕首(净1) + 逃脱计划(净0) + 防御」⇒ 最多降 1 张
    ///       ⇒ **P=1、P=2 两格在数学上必败**（不是「运气不好」，是那一手无论如何抽不到 0）；
    ///     · 根因一句话：用户把「净 1」的**早有准备**放在了**最底（下标 22）**——
    ///       而 P=1 需要的是「**手里**有一张净 1」，最底那张永远进不来。
    ///       换句话说：换位置**确实**不是随便换，它决定了「哪张牌落在最底」。
    ///
    ///   **交付版改动（只 3 格，其余 20 格与用户口径逐字一致）**：
    ///     用户：16 杂技 / 17 后空翻 / 18 投掷匕首 / 19 逃脱计划 / 20 防御 / 21 防御 / 22 早有准备
    ///     交付：16 杂技 / 17 后空翻 / 18 投掷匕首 / 19 防御     / 20 防御 / 21 早有准备 / 22 逃脱计划
    ///     ⇒ 「逃脱计划」从第 4 位沉到**最底**（净 0 的牌只配当弃牌喂料，这正是 v0.2.1242 的原始设计），
    ///       两张防御与早有准备整体上移一格。
    ///     P=1 手牌变成「防御 + 防御 + 早有准备」⇒ 早有准备(净1) 抽掉最底那张逃脱计划 = **正好抽空**；
    ///     P=2 手牌变成「投掷匕首 + 防御 + 防御」⇒ 匕首(净1) 抽上早有准备(净1) = **正好抽空**。
    ///
    ///   **验证（两个口径都跑了，脚本 `.tmp\sly-v1245-order.py` / `.tmp\sly-v1245-screen.py`）**：
    ///     · 静态逐格（P=0..8，抽牌堆 = 设计表后缀那一刻）：**7/7 全绿**
    ///       （用户原表 5/7，破 P=1、P=2）；
    ///     · 尾 7 全排列 2520 种里只有 170 种能让 P=0..6 全绿 ⇒ 再用**整场模拟**
    ///       （200 条随机节奏 × 14 回合 × 2 个随机种子，v0.2.1244 机制一字不动）复核这 170 种：
    ///       交付版 **99.9% / 99.9%**（v0.2.1244 现网 99.7% / 99.5% ⇒ 不掉且略升）；
    ///       用户原表 99.4% / 99.1%（那 1~2 个失败样本正是 P=1/P=2）；
    ///       「只差 2 格」的两种解（早期试过）只有 94.2~95.1% ⇒ **改动更少≠更好**，故取 3 格这支。
    ///     · 尾段锚定 7 格 vs 9 格：模拟结果**完全相同**（99.9% / 99.9%）⇒ 按用户口径取 **7**。
    ///
    /// ★★★ v0.2.1242（用户 2026-12-14 第 2 回合截图，逐字）：
    ///   「不是，你这么搞完之后**第二回合怎么办**（我需要**不论哪个回合**她抽牌堆剩 0~6 张
    ///     都能打华丽）？**那三张抽牌卡还是应该放在比较靠后的位置**，你可以把**逃脱计划也放到
    ///     靠后位置**，帮忙凑」
    ///
    ///   **v0.2.1241 错在哪（本版唯一根因）**：它把 `PREPARED / BACKFLIP / ACROBATICS`
    ///   摆在下标 **3/4/5**（= 抽牌堆**头部**）。而抽牌**永远从堆顶抽**，堆顶 = 下标最小那张
    ///   ⇒ 这三张**第 1 回合就被抽走**并被打掉/丢掉 ⇒ 之后抽牌堆里只剩 16 张垃圾
    ///   ⇒ **第 2 回合起抽牌堆再也降不到 0**，用户截图里那 4 条意图（4 伤 / 20 伤 /
    ///   6 能量格挡 / 华丽收场不可打）就是这个状态。
    ///   ⇒ 本版把 4 张有用的抽牌牌**全部挪到尾部**、`ESCAPE_PLAN` 摆最后。
    ///
    ///   **为什么「尾部」才对（机制，不是拍脑袋）**：
    ///     · `CharBossMonster.Turn.cs` 的 `PrepareTurn`（第 544~550 行）**每回合起手抽牌之前**
    ///       都调一次 `BossPiles.OrderDrawPile` ⇒ 抽牌堆永远按这张表排好序；
    ///     · 抽一张 = 拿走**下标最小**的那张 ⇒ 抽牌堆总是这张表的**保序子序列**，
    ///       于是「还剩 P 张」= 表里**下标最大的 P 张**，而「本回合起手抽到的 3 张」
    ///       = 表里下标 (20−P, 21−P, 22−P) 那三张；
    ///     · 放头部 ⇒ 第 1 回合抽光、之后的 P 只由垃圾决定 ⇒ 永远凑不出（v0.2.1241）；
    ///       放尾部 ⇒ **只有抽牌堆被磨到只剩最后几张时它们才进手** ⇒ 「任何回合、P=0~6」都成立。
    ///
    ///   **P=0~6 逐格为什么都能凑**（手牌 = 起手白抽的 3 张；下标见下表）：
    ///     P=6 手牌(14,15,16)=[打击,打击,杂技]  → 杂技3 →（抽到 17,18,19=后空翻/早有准备/
    ///                                            投掷匕首）→ 后空翻2 → 早有准备1 = 6，2 费
    ///     P=5 手牌(15,16,17)=[打击,杂技,后空翻] → 3+2 = 5，2 费
    ///     P=4 手牌(16,17,18)=[杂技,后空翻,早有准备] → 3+1 = 4，1 费
    ///     P=3 手牌(17,18,19)=[后空翻,早有准备,投掷匕首] → 2+1 = 3，1 费
    ///     P=2 手牌(18,19,20)=[早有准备,投掷匕首,防御] → 1+1 = 2，1 费
    ///     P=1 手牌(19,20,21)=[投掷匕首,防御,防御] → 1，1 费
    ///     P=0 堆已空 ⇒ 走 ② 直接打
    ///   ⇒ **每一格都留了冗余**：P=5/4/3 各有两个以上抽牌牌可选，P=6/1 各有一个
    ///     （6 只能 3+2+1、1 只能靠一张「净 1」的牌 ⇒ 数学上无法再做冗余，见报告）。
    ///   ⚠ 逐格手牌与「用哪几张/几费」全部由 `.tmp\sly-grandfinale-feasibility.py`
    ///     的**整场战斗模拟**算出来（8 回合 × 5 种玩家出牌节奏 + 200 条随机节奏），
    ///     不是手算的；那一份同时给出「旧顺序在 P=1~6 只有 12.6% 能打出来」
    ///     的对照（本版新顺序 = 87.8%）。
    /// </summary>
    public static List<string> DrawOrder() => new()
    {
        // ── 下标 0~2：3 个固定牌位（第 1 回合 7 张起手里的那三张，永不丢）──
        "SPEEDSTER",      // 0  速行者+（能力牌，打完离场）
        "BACKSTAB",       // 1  背刺（消耗）
        "GRAND_FINALE",   // 2  华丽收场（附魔王室认证）
        // ── 中间 18 张（下标 3~20）★★★ v0.2.1296：用户 2026-12-15 给的削弱版顺序（逐字照抄）──
        //    用户：「该削弱华丽猎了。在保持前三张和后 7 张不变的情况下，改和添加中间的牌
        //    （目前华丽收场的频率太高了）：翻越撑击、残影、偏折、打击、防御、连续反弹、防御、中和、
        //    谋杀、打击、防御、预判、闪躲翻滚、铭记死亡、触不可及、突然一拳、扫腿、防御」
        //    与上一版（13 张）相比：防御 1 → 4 张、新增 预判 `ANTICIPATE`、闪躲翻滚 `DODGE_AND_ROLL`
        //    ⇒ 牌组 23 → **28 张**（3 + 18 + 7）；**这两张都不抽牌**（净 0），所以凑华丽的算术不变。
        //    实测：落地/场 4.43 → **3.62**（-18%），而「抽牌堆 0~6 一定华」仍 **100.00%**
        //    （`.tmp/sly-v1316-28cards.out.txt`）。
        "FLICK_FLACK",    // 3  翻越撑击（1 费 7 群伤）
        "BLUR",           // 4  残影（1 费 5 格挡，格挡不清）
        "DEFLECT",        // 5  偏折（0 费 4 格挡）
        "STRIKE_SILENT",  // 6  打击
        "DEFEND_SILENT",  // 7  防御
        "RICOCHET",       // 8  连续反弹
        "DEFEND_SILENT",  // 9  防御
        "NEUTRALIZE",     // 10 中和
        "MURDER",         // 11 谋杀（★ 默认未升级 = 3 费，进阶 9 才升级）
        "STRIKE_SILENT",  // 12 打击 ×2（★ v0.2.1246：按「entry+第几次出现」逐张消费 ⇒ 这一格真的是第 2 张打击）
        "DEFEND_SILENT",  // 13 防御
        "ANTICIPATE",     // 14 预判（★ v0.2.1296 新加：0 费，本回合 +2 敏捷，**不抽牌**）
        "DODGE_AND_ROLL", // 15 闪躲翻滚（★ v0.2.1296 新加：1 费，4 格挡 + 下回合 4 格挡，**不抽牌**）
        "MEMENTO_MORI",   // 16 铭记死亡
        "UNTOUCHABLE",    // 17 触不可及
        "SUCKER_PUNCH",   // 18 突然一拳
        "LEG_SWEEP",      // 19 扫腿
        "DEFEND_SILENT",  // 20 防御
        // ── 尾段 7 张（下标 21~27，= `TailTemplateCount` 钉在堆底的那 7 格；用户要求**不动**）──
        "ACROBATICS",     // 21 ★ 抽 3（净 3）—— P=6 的唯一入口，也是 P=5/4 的主力
        "BACKFLIP",       // 22 ★ 抽 2（净 2）—— 不弃牌，P=5 与 P=3 的关键
        "DAGGER_THROW",   // 23 ★ 抽 1 弃 1（净 1）—— P=2/1 的入口（9 伤顺手）
        // ★★★ v0.2.1295（用户：「用无保留①独门技术吧……」）：尾段这一格（原「防御」）→ **独门技术**
        //   （净 2 / 1 费）。它把老失败的 17 例（P=6、手里只有杂技3、堆里只有匕首1+早准1 ⇒ 3+1+1=5）
        //   填成 3+2+1=6。⚠ v0.2.1289 那次测出的「放尾段 94.20%」是模拟器的 `gf.DECK` 没改
        //   （要加的牌根本没进牌堆）⇒ **那条旧结论作废**，v0.2.1295 才是真数（见 `.tmp/sly-v1308-final.out.txt`）。
        "EXPERTISE",      // 24 ★ 独门技术：抽 2（净 2）+ 本回合保留你的手牌（后者对她不生效，见 BossPiles）
        "DEFEND_SILENT",  // 25 垃圾（防御，给「本能反应」当弃牌燃料 / P≤2 的垫底）
        "PREPARED",       // 26 ★ 抽 1 弃 1（净 1，0 费）—— P=1 的**唯一解**：
                          //     它必须在**手里**（尾段倒数第二格），不能沉到最底（见类型注释）
        "ESCAPE_PLAN",    // 27 ★ v0.2.1280：按卡面**净减 1**（不再先往堆顶塞防御）——
                          //     只当弃牌喂料 + 被 P=1 那张「早有准备」抽掉，所以放在**最底**
    };

    /// <summary>
    /// 「本能反应」丢弃时的**优先级**（用户 2026-12-03；0 = 一定不会被丢弃，100 = 最先丢。
    /// 隐秘匕首已按用户第 2 轮口径**从卡组删除**）。
    /// 同一张牌出现两次（打击 / 防御）只能有一个数 —— 数值一样，无所谓。
    ///
    /// ★★ v0.2.1237（用户口径：「因为**谋杀的丢弃优先级太低**，并且**速行者、背刺和华丽收场占了三个牌位**，
    ///   导致第一回合如果打出足够数量的攻击牌，她只能在抽牌堆为空的时候才能打出华丽收场」）：
    ///   · **谋杀 `MURDER`：0 → 2**（进「可丢」区间）。0 意味着「永远留在手里」，她 5~6 张手里
    ///     一格被它长期占死 ⇒ 抽牌牌（杂技 / 早有准备 / 后空翻）挤不进来，也就凑不出华丽收场。
    ///     取 2（而不是更大的数）是为了让它**排在其他所有可丢牌之后**才被丢：
    ///     手里只要还有一张 `>=3` 的牌，丢的就不是它 —— 它仍是「她最值钱的一发」。
    ///     2 与 `NEUTRALIZE` 同值，平局按手牌顺序（确定性，见 `BossPiles.WorstOf`）。
    ///   · **速行者 `SPEEDSTER` / 背刺 `BACKSTAB`：见 <see cref="PriorityFuncFor"/>** ——
    ///     表里仍是 0（第 1 回合她一定会打它们，那之前不许丢），但「本场已经打出过」或
    ///     「已经过了第 1 回合（再也打不出去了）」时降到 2 ⇒ 不再白占牌位。
    ///   · **华丽收场 `GRAND_FINALE` 永远是 0**：它一被丢掉，整条四段 BGM / 重击逻辑就失效了
    ///     （`SlyBgm` 只认她打出的 `GRAND_FINALE`）。这条约束**没有被改动**。
    ///
    /// ★★★ v0.2.1242（用户口径：「那三张抽牌卡还是应该放在**比较靠后的位置**，你可以把
    ///   **逃脱计划也放到靠后位置**，帮忙凑」）—— **五张抽牌牌全部收到 1**：
    ///     `ESCAPE_PLAN` **6 → 1**、`DAGGER_THROW` **7 → 1**（另外三张本来就是 1）。
    ///   为什么必须收（否则新顺序白摆）：`BossPiles.WorstOf` 丢的是**优先级数值最大**的那张，
    ///   而 `ESCAPE_PLAN=6` / `DAGGER_THROW=7` 比 `NEUTRALIZE(2) / MURDER(2) / SUCKER_PUNCH(3)`…
    ///   **都大** ⇒ 手里「投掷匕首 + 谋杀」时，被「本能反应」丢掉的是**匕首**（7 > 2）
    ///   ⇒ 到手的链断在半路，抽牌堆照样降不到 0。
    ///   收到 1（与杂技/后空翻/早有准备同档）之后：只要手里还有**任意一张垃圾**（优先级 ≥2），
    ///   丢的一定是垃圾 ⇒ 五张抽牌牌**全部冻结在手**，直到它们真的被用来凑华丽收场。
    ///   ⚠ 没有取 0（永不丢）：0 会让它们长期占死手牌格位 —— v0.2.1237 的「谋杀牌位问题」
    ///     就是这么来的（见上面那段）。整场模拟里「优先级 0」比「优先级 1」差 5~10 个百分点
    ///     （`.tmp\sly-grandfinale-feasibility.py` 的 `mech` 表）。
    ///   ⚠⚠ **v0.2.1243 推翻了这段里的「不取 0」**（下一段是实证与理由）—— 当时的模拟把
    ///     「抽牌牌占牌位」算成了代价，却没算「1 档在全 1 档的手里**一样会被丢**」的代价；
    ///     实机日志证明后者大得多。留在这里只为记录判断是怎么变的。
    ///
    /// ★★★ v0.2.1243（用户 2026-12-14 第 3 回合截图，逐字）：
    ///   「？似乎是**后空翻和杂技被丢掉了**？另外**投掷匕首也能抽 1 张牌**」
    ///
    ///   **实机日志（mod_log 12:13:54 / 12:13:55 原样）**：
    ///     `本能反应：她打出攻击牌「WATCHER_FLURRY_OF_BLOWS」的对手出牌 ⇒ 当场丢弃 [ACROBATICS]、抽 1 张 [PREPARED]`
    ///     `本能反应：… ⇒ 当场丢弃 [BACKFLIP]、抽 1 张 [DAGGER_THROW]`
    ///   ⇒ 用户看到的这两张**确实是「本能反应」丢的**，不是被当燃料烧的（烧是另一笔，见下）。
    ///   为什么优先级 1 还会被丢：`BossPiles.WorstOf` 丢的是**手里优先级数值最大**的那张，
    ///   而那一刻她手里只有 `[GRAND_FINALE(0), BACKFLIP(1), PREPARED(1)]`
    ///   —— 除了 0 档的华丽收场，**全是 1 档的抽牌牌** ⇒ 1 档里必有一张被丢。
    ///   1 档只能保证「有垃圾(≥2)时先丢垃圾」，保证不了「全是 1 档时谁都不丢」。
    ///
    ///   **本版把四张「真·抽牌牌」冻结成 0（永不丢）**：
    ///     `ACROBATICS` **1 → 0**、`BACKFLIP` **1 → 0**、`PREPARED` **1 → 0**、`DAGGER_THROW` **1 → 0**。
    ///   依据：它们全在牌序**尾部**（下标 16~19），只有抽牌堆被磨到只剩最后几张时才进手
    ///   —— 进手的那一刻正是要用它们的时候，冻结的代价（占牌位）远小于被丢掉的代价。
    ///   `ESCAPE_PLAN` **仍是 1**：它净减 **0**（见 `GrandFinaleSilentBrain.PileReduction`）
    ///   ⇒ 对凑华丽没有任何用处，**专门留着当「本能反应」的弃牌喂料**
    ///   （这样手里同时有逃脱计划与杂技时，被丢的一定是逃脱计划）。
    ///
    ///   ⚠ **副作用（已知、已兜底）**：0 档变多以后，手里可能**一张可丢的都没有**
    ///     （例如 `[华丽收场, 杂技, 后空翻]`）。`BossPiles.DiscardOneByPriorityWithHooks` 这时
    ///     返回 `NoDiscardableMarker` 且**不改任何状态**；`InstinctReactionPower.SettleOne`
    ///     认出这个标记就**整笔跳过**（不丢也不抽）并打一行日志 ⇒ 不会崩、不会卡、手牌也不会越攒越多。
    ///     `GRAND_FINALE` **仍然是 0**（硬约束没动）。
    ///     ⚠⚠ **v0.2.1244 推翻的就是这条「整笔跳过」**：实机里它变成了常态（手里 7 张全 0 档
    ///     ⇒ 每张攻击牌都跳过），用户直接报「抽牌堆剩 3 张之后她怎么不抽牌/弃牌了」。
    ///     现在改成：动态保护（只冻结这一手要用的那几张）+ **兜底只抽 1 张**（见 `SettleOne`）。
    /// </summary>
    public static int DiscardPriority(string entry)
    {
        switch (entry)
        {
            // ★★★ v0.2.1244（用户 2026-12-14：「第一回合应该一定让速行者和刺杀最先出」+
            //   「抽牌堆剩 3 张之后打攻击牌她怎么不抽牌/弃牌了？」）：
            //   这三张是**永久保护**（永远 0、永远不丢）—— 用户点名的三个固定牌位。
            //   ⚠ 与 v0.2.1237 的「打过/过了第 1 回合就降成 2」相反：那一条本来是怕它们
            //   「白占牌位」，可速行者是能力牌（打完就离场）、背刺是消耗牌 ⇒ 它们在第 1 回合
            //   一定会被打出去、之后**再也不会回到手里** ⇒ 「永不丢」在实机上零代价
            //   （第 1 回合的起手 7 张就是 下标 0/1/2 这三张 + 4 张垃圾）。
            //   ⇒ `PriorityFor` 里那两行动态降级随之删除（见那里的注释）。
            case "SPEEDSTER": return 0;
            case "BACKSTAB": return 0;
            case "GRAND_FINALE": return 0;
            // ★★★ v0.2.1244：四张「真·抽牌牌」**从 0 退回 1（可丢）** —— 不再是「永不丢」。
            //
            //   为什么必须退（v0.2.1243 的实证，mod_log 12:37:27 / 12:37:29 / 12:37:36 /
            //   12:37:39 / 12:38:15 连续 5 次一模一样）：
            //     `牌堆：没有可丢的牌（手里 7 张全是优先级 0 / 不可丢）⇒ 这一笔「本能反应」整个跳过`
            //   那一刻她手里 = `[SPEEDSTER, BACKSTAB, GRAND_FINALE, ACROBATICS, BACKFLIP,
            //   PREPARED, DAGGER_THROW]` —— **七张全是 0 档** ⇒ `WorstOf` 返回 null
            //   ⇒ 「丢 1 抽 1」一笔都结算不了 ⇒ 玩家打多少张攻击牌她都不动（用户看到的
            //   「抽牌堆剩 3 张之后打攻击牌她怎么不抽牌/弃牌了」就是这个）。
            //   0 档只能保证「不被丢」，保证不了「还有别的牌可以丢」；真正该保护的只有
            //   **这一手凑华丽要用的那几张** ⇒ 换成 `PriorityFor` 里的**动态保护**
            //   （抽牌堆 ≤ 16 且华丽收场在手时，只把计划里那几张冻结成 0）。
            case "ACROBATICS": return 1;
            case "PREPARED": return 1;
            case "BACKFLIP": return 1;
            case "DAGGER_THROW": return 1;
            // ★ v0.2.1295：独门技术（尾段下标 19）与另外四张抽牌牌同档 1 —— 手里有垃圾（≥2）时先丢垃圾，
            //   只有「手里全是零件」时它才可能被本能反应丢掉（模拟也是按 1 档算的）。
            case "EXPERTISE": return 1;

            // ★★★ v0.2.1320：**6 → 1**（回到 v0.2.1242 的档位）。
            //
            //   用户 2026-12-16 实机截图（回合 11、手牌 [华丽收场, 后空翻, 独门技术, 扫腿]、抽牌堆 1 张）：
            //   「？？？你不是说 100% 吗」。根因就是这一行：
            //     · v0.2.1244 把逃脱计划从 1 提到 **6**（「优先当弃牌喂料」）；
            //     · 而 v0.2.1295~1316 那些「100%」全是**用 ESCAPE_PLAN = 1 的旧表**测的
            //       （`.tmp/sly-v1316-28cards.py` 用 `prio_policy="cand-net1-0"`，只覆盖了
            //        DAGGER_THROW / PREPARED 两张，ESCAPE_PLAN 还是 `PRIO` 的 1）⇒ 模拟器与实机
            //        在这一格上不一致，100% 是**测错了**，不是实现退化。
            //   实测（`.tmp/sly-v1318-ship.py`，28 张牌组、2 种子 × 200 节奏 × 14 回合）：
            //     ESCAPE_PLAN = 1 ⇒ **1446/1446 = 100.00%**（大样本 17680/17680）；
            //     ESCAPE_PLAN = 6 ⇒ 1410/1458 = **96.71%**（失败分布 {1:33, 6:15}）。
            //   档位全扫（`.tmp/sly-v1319-prio-sweep.py`）：0（永不丢）= 90.09%、
            //     2 = 96.57%、3/4/5/6 = 96.71% ⇒ **只有 1 能到 100%**。
            //   机理：那一格上她手里是 `[华丽收场, 后空翻(0=这一手要用的), 独门技术(1), 逃脱计划(1~6)]`，
            //     丢 6 档 ⇒ 丢掉的正是 P=1 唯一解（逃脱计划）；丢 1 档且平局取**手牌靠前**的那张
            //     ⇒ 丢独门技术、留下逃脱计划 ⇒ 下一笔本能反应后依然能凑出 P=1。
            //   ⚠ 代价：又回到「手里全是抽牌牌时会没东西可丢」那种工况 —— 那条早有兜底
            //     （`InstinctReactionPower.SettleOne`：没有可丢的就仍然抽 1 张）。
            case "ESCAPE_PLAN": return 1;
            case "NEUTRALIZE": return 2;
            // ★ v0.2.1237：0 → 2（可丢区间，但排在所有 >=3 的牌之后才丢）
            case "MURDER": return 2;
            case "SUCKER_PUNCH": return 3;
            // ★★★ v0.2.1257：`case "SURVIVOR": return 4;` **整条删除** —— 她 23 张卡组里
            //   已经没有「生存者」了（下标 3 换成了防御）。万一有别的模组/事件往她手里塞一张
            //   生存者，它会落到 `default: return 50`（中间档，可丢），不会变成「永不丢」也不会崩。
            case "DEFLECT": return 5;
            case "DEFEND_SILENT": return 9;
            case "STRIKE_SILENT": return 10;
            case "BLUR": return 11;
            case "LEG_SWEEP": return 12;
            case "UNTOUCHABLE": return 97;
            case "FLICK_FLACK": return 98;
            case "RICOCHET": return 99;
            case "MEMENTO_MORI": return 100;
            default: return 50;                   // 小刀等 token：中间档
        }
    }

    /// <summary>这张牌是不是「一定不会被丢弃」（优先级 0）。</summary>
    public static bool NeverDiscard(string entry) => DiscardPriority(entry) == 0;

    // ── ★★★ v0.2.1244：**动态保护**（换成「保护这一手要用的那几张」） ──────────────

    /// <summary>
    /// 她本场**已经打出过**哪些 entry（纯记账，判据同步，不影响联机确定性）。
    /// ★ v0.2.1244：现在只用来打日志 —— 「打过就降成可丢」那条动态规则已经删掉
    /// （用户口径：速行者 / 背刺 / 华丽收场是**永久保护**的三个牌位）。
    /// </summary>
    private static readonly Dictionary<Monsters.CharBossMonster, HashSet<string>> PlayedThisCombat = new();

    private static int _priorityLogs;

    /// <summary>
    /// 「这一手凑华丽真正要用的那几张抽牌牌」—— 由 `GrandFinaleSilentBrain.Plan` 在算完计划后写入
    /// （见 <see cref="NoteFinalePieces"/>）。只有它们在动态规则里会被冻结成「永不丢」。
    /// </summary>
    private static readonly Dictionary<Monsters.CharBossMonster, HashSet<string>> FinalePieces = new();

    /// <summary>这些是「能净减少抽牌堆」的牌 = 凑华丽的零件（★ v0.2.1244 单独抽出来）。</summary>
    public static bool IsDrawCardEntry(string entry)
        => entry == "ACROBATICS" || entry == "BACKFLIP" || entry == "PREPARED"
        || entry == "DAGGER_THROW" || entry == "ESCAPE_PLAN"
        || entry == "EXPERTISE";   // ★ v0.2.1295：独门技术（抽 2 = 净 2）

    /// <summary>
    /// ★★★ v0.2.1244：**这一手真正需要的那几张抽牌牌**（`GrandFinaleSilentBrain.Plan` 算完计划后调）。
    /// 传空集合 = 这一手没有要保护的东西（例如华丽收场已经打出去了）。
    ///
    /// 为什么由 `Plan` 写而不是在 <see cref="PriorityFor"/> 里现算：现算要跑一遍
    /// `TryFindExactChain` 的子集/连锁搜索，而「本能反应」是**玩家每打一张攻击牌就触发一次**
    /// （实机一分钟十几笔），现算等于把搜索塞进每一笔的同步路径里。
    /// 计划本身也是纯同步状态算出来的（手牌 / 抽牌堆 / 能量），并且**每一笔「本能反应」之后
    /// 都会立即重算一次**（`InstinctReactionPower.AfterCardPlayed` → `ReplanFromRealHand`）
    /// ⇒ 两端读到的永远是同一份集合，联机确定性不变。
    /// </summary>
    public static void NoteFinalePieces(Monsters.CharBossMonster? boss, IEnumerable<string>? entries)
    {
        if (boss == null) return;
        try
        {
            if (!IsGrandFinale(boss)) return;
            if (!FinalePieces.TryGetValue(boss, out var set))
            {
                set = new HashSet<string>(StringComparer.Ordinal);
                FinalePieces[boss] = set;
            }
            set.Clear();
            if (entries == null) return;
            foreach (var e in entries)
                if (!string.IsNullOrEmpty(e)) set.Add(e);
        }
        catch { /* 纯记账 */ }
    }

    /// <summary>
    /// ★ v0.2.1258：`FinalePieces`（「这一手要保护的抽牌牌」那份集合）的**廉价指纹**。
    ///
    /// 为什么需要：`BossSlyPreview.Refresh` 每帧要判断「能不能整段跳过」，
    /// 而丢弃优先级里影响结果的一个输入就是这份集合（它由 `Plan` 写）。
    /// 只要它变了，`WorstOf` 的结果就可能变 ⇒ 必须进状态签名。
    /// 这里只做一次哈希（集合通常 0~3 个元素，无分配、无遍历手牌）。
    /// ⚠ `string.GetHashCode()` 在同一进程内是确定的（跨进程会随机化）——
    ///   这里只在**同一个客户端**里前后比对，不跨进程、不进联机校验和 ⇒ 安全。
    /// </summary>
    public static int FinalePiecesStamp(Monsters.CharBossMonster? boss)
    {
        try
        {
            if (boss == null) return 0;
            if (!FinalePieces.TryGetValue(boss, out var set) || set == null || set.Count == 0) return 0;
            int h = 0;
            foreach (var e in set)
            {
                if (!string.IsNullOrEmpty(e)) h += e.GetHashCode();
            }
            return h;
        }
        catch { return 0; }
    }

    /// <summary>这一手是不是真的需要这张抽牌牌（= 它的 entry 在 `NoteFinalePieces` 那份集合里）。</summary>
    private static bool IsProtectedPiece(Monsters.CharBossMonster? boss, string entry)
    {
        try
        {
            return boss != null && FinalePieces.TryGetValue(boss, out var set) && set.Contains(entry);
        }
        catch { return false; }
    }

    /// <summary>
    /// ★★★ v0.2.1244：**动态保护的生效条件** —— 「抽牌堆 ≤ 窗口上限」且「手里有华丽收场」。
    /// 两条都是纯同步量（抽牌堆张数、手牌内容、写死的 16）⇒ 两端算出来一致。
    /// </summary>
    private static bool InProtectWindow(Monsters.CharBossMonster? boss)
    {
        try
        {
            var pcs = boss?.Shadow?.PlayerCombatState;
            if (pcs == null) return false;
            if (pcs.DrawPile.Cards.Count > DrawCardProtectPileMax) return false;
            foreach (var c in pcs.Hand.Cards)
            {
                if (c == null) continue;
                string e;
                try { e = c.Id.Entry; } catch { continue; }
                if (e == "GRAND_FINALE") return true;
            }
            return false;
        }
        catch { return false; }
    }

    /// <summary>
    /// 她打出一张牌的记账（由 `CharBossMonster.PlayOne` 与 `SlyBgm.OnBossCardPlayed` 同一处调）。
    /// ★ v0.2.1244：只当日志 —— 速行者/背刺已改成**永久保护**（见 `DiscardPriority` 的注释）。
    /// </summary>
    public static void NotePlayed(Monsters.CharBossMonster? boss, string? entry)
    {
        if (boss == null || string.IsNullOrEmpty(entry)) return;
        try
        {
            if (!IsGrandFinale(boss)) return;
            if (!PlayedThisCombat.TryGetValue(boss, out var set))
            {
                set = new HashSet<string>(StringComparer.Ordinal);
                PlayedThisCombat[boss] = set;
            }
            if (!set.Add(entry!)) return;
            if (_priorityLogs++ < 40)
            {
                Logger.Log($"[CharBoss] 华丽猎：本场已打出「{entry}」"
                           + (entry == "SPEEDSTER" || entry == "BACKSTAB"
                              ? "（能力牌 / 消耗牌 ⇒ 不会再回到手里，但按用户口径仍是**永久保护** 0 档）"
                              : "（记账只进日志）"));
            }
        }
        catch { /* 纯记账 */ }
    }

    /// <summary>
    /// **本回合实际生效的丢弃优先级** —— ★★★ v0.2.1244 重写（用户 2026-12-14 口径）：
    ///
    ///   ① **永久保护（永远 0）**：`GRAND_FINALE` / `SPEEDSTER` / `BACKSTAB`
    ///      —— 用户点名的三个固定牌位，任何工况下都不丢。
    ///   ② **动态保护（条件性 0）**：只有「抽牌堆 ≤ <see cref="DrawCardProtectPileMax"/>(16) 张」
    ///      **且**「手里有华丽收场」时，才把**这一手真正要用的那几张抽牌牌**
    ///      （`GrandFinaleSilentBrain.TryPlanGrandFinaleDraws` / `TryFindExactChain` 选出来的子集）
    ///      冻结成 0；**其余抽牌牌一律可丢**（优先级 1）。
    ///   ②′ **已删除（v0.2.1255）**：原来「窗口内额外永久保护 `ACROBATICS` / `BACKFLIP`」那一档
    ///      按用户口径撤掉了（「没这个必要吧，肯定有不用给它们保留就能保证一定能华出来的方案」）
    ///      ⇒ 她俩现在回到普通可丢（1 档），只剩 ②″ 的动态保护。模拟数据见 `PriorityFor` 里那段。
    ///   ③ **其余一律按表可丢**：`ESCAPE_PLAN` 6（专门的弃牌喂料）→ 偏折 5 → … → 名牌 100。
    ///
    ///   为什么 v0.2.1243 的「四张抽牌牌全冻结成 0」必须推翻：实机 mod_log 12:37:27 起连续 5 次
    ///   `牌堆：没有可丢的牌（手里 7 张全是优先级 0 / 不可丢）⇒ 这一笔「本能反应」整个跳过`
    ///   —— 手里七张正好是「三个固定牌位 + 四张抽牌牌」，全是 0 档 ⇒ 一张都丢不了
    ///   ⇒ 「丢 1 抽 1」整笔停摆（用户看到的「抽牌堆剩 3 张之后打攻击牌她怎么不抽牌/弃牌了」）。
    ///   动态保护把「保护」收窄到**真的要用**的那 1~3 张 ⇒ 手里永远有东西可丢。
    ///
    /// 判据全部是**同步量**（手牌内容、抽牌堆张数、计划里那几张的 entry、写死的 16）
    /// ⇒ 联机两端算出来的永远是同一张牌。
    /// </summary>
    public static int PriorityFor(Monsters.CharBossMonster? boss, string entry)
    {
        // ① 三个固定牌位：永久保护（用户 2026-12-14 口径）
        if (entry == "GRAND_FINALE") return 0;        // ⚠ 硬约束：华丽收场永远不许被丢弃
        if (entry == "SPEEDSTER") return 0;           // ★ v0.2.1244：永久保护（原来是「打过/第 2 回合起降成 2」）
        if (entry == "BACKSTAB") return 0;            // ★ v0.2.1244：永久保护

        // ★★★ v0.2.1276（用户 2026-12-15：「第二个你看看能不能通过改抽牌堆中部分牌的顺序或者**弃牌优先级**
        //   做到一定能在抽牌堆为 0~6 时能华出来（这应该是有解的）」）——
        //   **「净 1」的两张（投掷匕首 `DAGGER_THROW` / 早有准备 `PREPARED`）提到 0 档：本能反应永不丢它们。**
        //
        //   为什么是这两张（整场模拟 + 失败归类给的唯一有效杠杆，见 `.tmp\sly-v1276-sim.out.txt` ⑤与
        //   `.tmp\sly-v1276-final.out.txt`）：
        //     · 「抽牌堆 ≤6 ∧ 华丽在手 ⇒ 凑不出」的失败**几乎全是**「净 1 的牌躺在**弃牌堆**里」这一种：
        //       P=1 差一张净 1、P=4 手里只有 杂技3+后空翻2（3+2=5≠4）、P=6 手里只有杂技3（3+2=5≠6）——
        //       这三类占了失败工况的绝大多数，而它们的唯一解都是「再来一张净 1」；
        //     · 同一次模拟里把**尾段 7 张的 2520 种排列**全试过：**一格都救不回来（0/50）**
        //       ⇒ 换牌序没用（失败与「堆里那张排第几」无关，与「它在不在堆里」有关）；
        //     · 加上「第 2 张早有准备 / 投掷匕首 / 后空翻」（E5/E6/E7）：85.0% / 84.9% / 85.7%，
        //       与不加（85.7%）**没有区别** ⇒ 也不用加牌。
        //     这一条把口径从 **82.5% → 85.7%**（`.tmp\sly-v1276-final.out.txt` 的 E1 → E2）。
        //   ⚠ 代价：这两张 0 档之后，手里只剩「三个固定牌位 + 这两张」时本能反应会没有可丢的牌——
        //     那一条早有兜底（`InstinctReactionPower.SettleOne`：没有可丢的就**仍然抽 1 张**），不会停摆。
        //   ⚠ 不碰 `ACROBATICS` / `BACKFLIP`：用户 2026-12-14 明确否决过给它们保留/永久保护
        //     （「后空翻和杂技为什么有保留？没这个必要吧」），而且模拟里把四张全冻成 0 档反而更差（85.7% → 79%）。
        if (entry == "DAGGER_THROW") return 0;        // ★ v0.2.1276：净 1 ⇒ 凑华丽的最后一块拼图，永不丢
        if (entry == "PREPARED") return 0;            // ★ v0.2.1276：净 1（且 0 费）

        // ★★★ v0.2.1293（用户 2026-12-15：「**保留不等于不能弃**。你重新做好我再测试」）——
        //   v0.2.1292 我顺手把杂技/后空翻/逃脱计划也提到了 0 档（= 本能反应永不丢），那是错的：
        //   **「保留」只表示「回合末不弃手牌」**，跟「本能反应能不能把它丢掉」是两件事。
        //   ⇒ 这三条 0 档**已删除**；她只保留「打上『保留』关键字」这一半（见 `Plan` 里那段）。
        //   （投掷匕首 / 早有准备 的 0 档是 v0.2.1276 的既有决定，属于另一条线，未动。）

        // ★★★ v0.2.1277 曾把杂技 `ACROBATICS` / 后空翻 `BACKFLIP` 也提到 0 档（配合「保留」才到 100%）。
        //   ★★★ v0.2.1279：因为用户要「不常驻保留」（手牌 = 华丽收场 + 每回合抽 3 张）而**一起撤掉** ——
        //   实测（`.tmp\sly-v1278-menus.out.txt`）不保留时把四张全冻成 0 档反而更差：
        //   **87.7% → 79.3%**（本能反应能丢的牌被抽干，手牌结构变坏）。所以这里只留上面那两张净 1。

        int basePriority = DiscardPriority(entry);
        if (basePriority <= 0) return 0;              // 表里其它 0 档（目前没有）

        bool inWindow = IsDrawCardEntry(entry) && InProtectWindow(boss);
        if (inWindow)
        {
            // ②′ **已整段删除（v0.2.1255，用户 2026-12-14 口径）**：
            //   「**后空翻和杂技为什么有保留？**是你为了保证一定能华出来吗？没这个必要吧，
            //     肯定有不用给它们保留就能保证一定能华出来的方案 —— 杂技放倒数第七，
            //     只要抽到它就说明抽牌堆中的牌小于等于 6 了，然后打杂技抽上来后空翻、
            //     投掷匕首、早有准备，肯定能凑出来啊」
            //   ⇒ v0.2.1244 那条「窗口内 `ACROBATICS` / `BACKFLIP` 永久保护（0 档）」**撤掉**，
            //     现在它们回到**普通可丢（1 档）**，只由 ②″ 的动态保护按「这一手真正要用的那几张」冻结。
            //   依据（`.tmp\sly-v1255-sim.py`，与 ⑤/⑦ 一起重跑的整场模拟，200 条随机节奏 × 14 回合）：
            //     · 旧模型（洗牌时按设计表排序 —— 与历史表同口径）：**97.4% / 99.2%**（上一版 99.9% / 99.9%），
            //       落地 **3.86 / 3.94** 次/14 回合（上一版 4.53 / 4.59）⇒ 都还在 95% 验收线上；
            //     · 实机模型（洗牌只搬牌、不排序）：上一版其实只有 **80.1% / 81.1%**，
            //       本版（含 ⑤⑦）**97.4% / 99.2%** ⇒ 明显更好（详见 `BossPiles.Reshuffle` 的注释）。
            //   详见构建 Tag 与报告（数字由那一版模拟给出，这里只留结论）。
            //   ⚠ 三条硬约束一个字没动：`GRAND_FINALE` 永不丢（上面那一行）、
            //     原版 `GrandFinale.IsPlayable`（抽牌堆为空）、只用同步状态。

            // ②″ **这一手真正需要的那几张**（`TryPlanGrandFinaleDraws` / `TryFindExactChain` 选出的子集）
            if (IsProtectedPiece(boss, entry))
            {
                if (_priorityLogs++ < 60)
                {
                    Logger.Log($"[CharBoss] 华丽猎丢弃优先级：「{entry}」本回合**冻结成永不丢**（0 档）"
                               + "—— 它是这一手凑华丽要用的那几张之一（动态保护）；"
                               + "没有选中的抽牌牌（含逃脱计划）照表可丢");
                }
                return 0;
            }

            // ★ v0.2.1255：**不再有「永远保护」的抽牌牌** —— 杂技 / 后空翻 现在就是普通可丢（1 档）。
            //   这一行日志专门让实机看得出「撤掉保护」真的生效了（用户要的证据）。
            if (_priorityLogs++ < 60)
            {
                Logger.Log($"[CharBoss] 华丽猎丢弃优先级：「{entry}」= {basePriority} 档（**普通可丢**）"
                           + $"—— v0.2.1255 起杂技/后空翻**没有**永久保护了"
                           + $"（抽牌堆 {PileNow(boss)} 张 ≤ {DrawCardProtectPileMax}、华丽收场在手，"
                           + "但它不在「这一手要用的那几张」里 ⇒ 照表可丢）");
            }
        }

        return basePriority;                          // ③ 其余照表（抽牌牌 1、逃脱计划 6、垃圾 9~100）
    }

    /// <summary>她现在的抽牌堆张数（只用于日志；取不到给 -1）。</summary>
    private static int PileNow(Monsters.CharBossMonster? boss)
    {
        try { return boss?.Shadow?.PlayerCombatState?.DrawPile.Cards.Count ?? -1; }
        catch { return -1; }
    }

    /// <summary>
    /// 给 `BossPiles.DiscardOneByPriorityWithHooks` 用的委托（它要的是 `Func&lt;string,int&gt;`）。
    /// </summary>
    public static Func<string, int> PriorityFuncFor(Monsters.CharBossMonster? boss)
        => entry => PriorityFor(boss, entry);

    /// <summary>
    /// 遗物（7 件）。
    ///
    /// ★★ v0.2.1239（用户 2026-12-14 当场授权：「需要加灯笼或准备背包吗？**如果要加的话把锚换掉**」）：
    ///   第 7 件**锚 `Anchor` → 准备背包 `BagOfPreparation`**。
    ///
    ///   为什么换的是准备背包、不是灯笼（算术，逐格在报告里也列了一遍）：
    ///     · 第 1 回合起手 5 张里有 3 张是「永不丢弃」的固定牌位（速行者+ / 背刺 / 华丽收场）
    ///       ⇒ **只有 2 个空位**能放抽牌牌；能净减少抽牌堆的牌最大是杂技 3、后空翻 2
    ///       ⇒ 2 个空位的上界 = **5 张**（逃脱计划净减 0，见 `GrandFinaleSilentBrain.PileReduction`）。
    ///     · **灯笼**只给第 1 回合 +1 能量 ⇒ 空位还是 2 个 ⇒ 上界仍是 5 ⇒ **对「抽牌堆 6」完全无效**
    ///       （6 卡的是空位，不是能量）。
    ///     · **准备背包**让起手 **5 → 7 张** ⇒ 空位 **2 → 4 个** ⇒ 杂技3 + 后空翻2 + 早有准备1 = **正好 6**
    ///       （费用 1+1+0 = 2，第 1 回合正好 2 费）⇒ 4/5/6 全部可解。
    ///
    ///   代价（用户已同意）：第 1 回合少 10 点格挡。她首回合本来就有 537/550 的血池，
    ///   这一手的主要伤害来自「速行者+ / 背刺」，10 点格挡约等于替玩家省下 1 张攻击牌的伤害 ⇒
    ///   对胜负影响很小；换来的是「华丽收场」在第 1 回合真的能落地（四段 BGM / 重击也跟着落地）。
    ///
    ///   ⚠ 原版的「准备背包」钩子（战斗开始多抽 2 张）对**影子玩家**不派发（和「锚」同一个坑，
    ///     见 v0.2.1210 的复盘）⇒ 那 2 张由 `CharBossMonster.PrepareTurn` 里写死的起手张数补上
    ///     （`BAG_OF_PREPARATION` 分支），不是靠这个类。**★ v0.2.1275：这一段已经删掉了 —— 准备背包整件拆除。**
    ///
    /// ★★ v0.2.1240（用户 2026-12-14：「**佩尔之肉 → 烫嘴可可**（第一回合获得 4 费）、
    ///   **布质果实 → 带刺手甲**（每回合加一费，但**能力牌的耗能增加 1**）」）：
    ///   为什么换 —— 用户的诊断是「**速行者用掉了 2 费**，导致她第一回合没费打后空翻或杂技
    ///   （现在剩 3 张牌时为了凑华丽甚至速行者都不出了）」。
    ///
    ///   反编译实证（`.recon\src-decompiled\_types\MegaCrit\Sts2\Core\Models\Relics\`）：
    ///     · **烫嘴可可 `VeryHotCocoa`**（`VERY_HOT_COCOA`，Ancient）：`CanonicalVars` = `EnergyVar(4)`；
    ///       `AfterSideTurnStart` 里 `participants.Contains(Owner.Creature) && Owner.PlayerCombatState.TurnNumber <= 1`
    ///       ⇒ `PlayerCmd.GainEnergy(4, Owner)`。**没有别的附带**。
    ///     · **带刺手甲 `SpikedGauntlets`**（`SPIKED_GAUNTLETS`，Ancient）：`CanonicalVars` = `EnergyVar(1)`；
    ///       `ModifyMaxEnergy(player, amount)` ⇒ `player != Owner ? amount : amount + 1`（**每回合** +1 能量）；
    ///       `TryModifyEnergyCostInCombat(card, cost, out modified)` ⇒
    ///       `card.Owner.Creature != Owner.Creature || card.Type != CardType.Power → false`，否则 `+1`。
    ///     · **佩尔之肉 `PaelsFlesh`**（被换掉的）：`ModifyMaxEnergy` ⇒ **第 3 回合起**才 +1。
    ///     · **布质果实 `LoomingFruit`**（被换掉的）：`AfterObtained` 里 `CreatureCmd.GainMaxHp(31)`
    ///       —— 影子玩家的「拾起时」钩子**永远不触发**（`BossDefinition.HpBonus` 的注释就写着这条），
    ///       所以这 31 点血**从来没到账过** ⇒ 换掉它不会掉血。
    ///
    ///   她 23 张卡组里**只有「速行者」是能力牌**（`Speedster : base(2, CardType.Power, …)`，
    ///   升级只加 `Innate`、不改费用）⇒ 手甲的「能力牌 +1 费」只作用在速行者身上：**2 → 3 费**。
    /// </summary>
    // ★★★ v0.2.1275（用户 2026-12-15：「她的强度明显超标了（快赶上 1 代最终 boss 心脏了），
    //   能不能把她的**准备背包**删掉的同时保证她第一回合也能华出来？」）
    //   ⇒ **准备背包 `BagOfPreparation` 已删除**（遗物 7 件 → 6 件），第 1 回合起手 **7 → 5 张**
    //     （`CharBossMonster.PrepareTurn` 里写死的 `handSize = upcoming == 1 ? 5 : 3` 本来就是这个数，
    //      v0.2.1239 才加的 +2 那一支，本版把那一段整块删掉了）。
    //   ⚠ 关于「第一回合也能华出来」——**它跟准备背包无关，而且在删之前也从没发生过**（实机实证）：
    //     · 她的抽牌堆是 23 张的固定牌序，第 1 回合起手抽的那一刻堆里就是 **23 − 起手数**：
    //       有背包 16 张、没背包 18 张 —— 而华丽收场要求**堆空**（`GrandFinale.IsPlayable`），
    //       0~6 的凑华丽窗口连门都摸不到；
    //     · 起手那几张按 `DrawOrder()` 前几位固定是
    //       `[SPEEDSTER, BACKSTAB, GRAND_FINALE, FLICK_FLACK, BLUR(, DEFLECT, STRIKE_SILENT)]`
    //       ⇒ 有背包时的第 6、7 张是「偏折 + 打击」两张**不抽牌**的牌（白送 1 格挡 + 9 伤害），
    //       **一张凑华丽的零件都没有**；
    //     · 实机日志实证（`mod_log.txt` 21:32:33 / 21:41:07 / 21:41:24，三场全部一致）：
    //       `回合 1 手牌 7 张 [SPEEDSTER,BACKSTAB,GRAND_FINALE,FLICK_FLACK,BLUR,DEFLECT,STRIKE_SILENT]
    //        能量 7 抽牌堆 16 弃牌堆 0` ⇒ 第 1 回合那只手**根本没进过凑华丽**（堆 16 > 窗口 6）。
    //     所以删掉准备背包：【第 1 回合能不能华】一个字都没变（她本来就不行），
    //     真正被砍掉的是那两张白送的牌（以及整局少抽的 2 张）。若哪天要让她第 1 回合真能华，
    //     必须动**牌数/牌序**（例如把起手抽牌堆直接压到 ≤6），那是另一件事，等用户点头。
    // ★★★ v0.2.1283（用户 2026-12-15：「那改成她每回合抽 4 吧。把**烫嘴可可**换成**佩尔之血**
    //   （每回合多抽 1），把**带刺手甲**换成**贤者之石**，在贤者之石后面加上**灯笼**
    //   （高进阶就是在贤者之石和绷带之间）」）：
    //     · **佩尔之血 `PAELS_BLOOD`**（Ancient，换掉烫嘴可可）：反编译 `ModifyHandDraw(player, count)`
    //       + `CardsVar(1)` ⇒ **每回合多抽 1 张** ⇒ 起手 **3 → 4 张**（第 1 回合 5 → 6，蛇之戒指的 +2 还在）；
    //     · **贤者之石 `PHILOSOPHERS_STONE`**（Ancient，换掉带刺手甲）：`EnergyVar(1)` + 敌人 +1 力量
    //       ⇒ **每回合 +1 能量**（代价：所有敌人开场 +1 力量）；
    //     · **灯笼 `LANTERN`**（Common，新加、排在贤者之石**后面**）：第 1 回合 +1 能量
    //       （由 `PrepareTurn` 的通用灯笼预算给，见 `EnergyForTurn` 的注释）；
    //     · 高进阶（A8）那件**绷带 `ToughBandages`** 是 `AscensionRelics` 追加的 ⇒ 排在最末
    //       ⇒ 顺序自然就是「… 贤者之石 → 灯笼 → 绷带」，正是用户要的「在贤者之石和绷带之间」。
    //   ⚠ 烫嘴可可那 +4 能量（仅第 1 回合）与带刺手甲的「能力牌 +1 费」都随之消失
    //     （`GrandFinaleSilentBrain.CostOf` 那条兜底按「身上真有带刺手甲」判断 ⇒ 自动落空）。
    // ★★★ v0.2.1287（用户 2026-12-15：「**先回退到抽 3 吧**（把两个先古遗物改回去，灯笼去掉）」）：
    //   v0.2.1283 那套「佩尔之血 / 贤者之石 / 灯笼 + 每回合抽 4」**整组撤回** ——
    //   模拟实证它的覆盖率比抽 3 低得多（抽 4 + 不保留 = 84.98%，抽 3 + 不保留 = 98.89%，
    //   见 `.tmp\sly-v1285-keep4.out.txt` / `.tmp\sly-v1284-tail4.out.txt`），
    //   而且重排尾段 7 张、加牌都救不回来。⇒ 回到：
    //     第 5 件 **烫嘴可可 `VeryHotCocoa`**（第 1 回合 +4 能量）、
    //     第 6 件 **带刺手甲 `SpikedGauntlets`**（每回合 +1 能量 / 能力牌 +1 费）、
    //     **灯笼已移除**（`BossRelicHookBridge` 里那道「灯笼对华丽猎也压掉」的扩展留着 ——
    //     她不再有灯笼，所以永远不会触发，将来若再加回来也不用重写）。
    public static List<Type> Relics() => new()
    {
        typeof(RingOfTheSnake),        // 蛇之戒指：第 1 回合 +2 张（她起手 5 = 3 + 2）
        typeof(NeowBlessing),          // 涅奥的祝福（所有 Boss 都是第 2 件）
        typeof(BagOfMarbles),          // 弹珠袋：战斗开始给所有敌人易伤
        typeof(VeryHotCocoa),          // ★ v0.2.1240 / 1287 回退：烫嘴可可 —— 第 1 回合 +4 能量
        typeof(CloakClasp),            // ★ v0.2.1249：斗篷扣（换掉绷带）—— 回合结束每有一张手牌 +1 格挡
        typeof(SpikedGauntlets),       // ★ v0.2.1240 / 1287 回退：带刺手甲 —— 每回合 +1 能量 / 能力牌 +1 费
        typeof(Permafrost),            // ★★ v0.2.1478 增强华丽猎：给她加一个永冻冰晶（用户 2026-12-19）
        // ★ v0.2.1275：**准备背包 `BagOfPreparation` 已删除**（用户：「她的强度明显超标了…把她的准备背包删掉」）
    };

    // ── ★★★ v0.2.1249（用户 2026-12-14：「**削弱华丽猎**：把**绷带换成斗篷扣**，
    //    **进阶 8 改为获得绷带而不是升级那几张卡牌**」）──────────────────────────────
    //
    //   ① **绷带 `ToughBandages` → 斗篷扣 `CloakClasp`**（反编译实证，见
    //      `.recon\src-decompiled\_types\MegaCrit\Sts2\Core\Models\Relics\`）：
    //        · **绷带 `ToughBandages`**（`TOUGH_BANDAGES`，Rare，`BlockVar(3)`）：
    //          `AfterCardDiscarded` ⇒ `card.Owner == Owner && Owner.Creature.Side == CurrentSide`
    //          ⇒ `CreatureCmd.GainBlock(Owner.Creature, Block)`。也就是「**你每在你的回合**丢弃
    //          一张牌，获得 3 点格挡」——「本能反应」每触发一次（玩家每打一张攻击牌）就要丢 1 张牌
    //          ⇒ 她每回合能白拿十几点格挡，**这正是要被削掉的那份强度**。
    //        · **斗篷扣 `CloakClasp`**（`CLOAK_CLASP`，Rare，`BlockVar(1, Unpowered)`）：
    //          `BeforeSideTurnEnd(participants)` ⇒ 只在自己那一侧回合结束、且 `participants` 含她
    //          ⇒ `格挡 = 手牌张数 × Block`（**每张手牌 1 点**、无来源加成）。她回合结束手里通常
    //          3~7 张 ⇒ 大概 3~7 点格挡/回合，且**只在她自己回合结束时给一次**（不随弃牌次数滚雪球）。
    //   ② 这份换法**不会掉效果、也不会双份**：原版 `BeforeSideTurnEnd` 对影子玩家不广播，所以
    //      `Core/CloakClaspPlays.RunAtTurnEnd` 早就在 `CharBossMonster.PlayPlannedCards`
    //      的「回合结束遗物钩子」那一段之后（**丢手牌之前**）照卡面补结算了一次，而且是按
    //      `Relic.Id.Entry == "CLOAK_CLASP"` 判断 ⇒ **只要遗物表里换成它就自动生效**。
    //   ③ 绷带那条**手动补跑**（`BossPiles.GrantBandagesBlock`）随之删掉：它只在这件遗物存在时
    //      才会动手，而工程里只有华丽猎带过绷带（变体进阶 8 现在改发它，见
    //      `BossDefs → SILENT_GRAND_FINALE.AscensionRelics`）—— 见 `BossPiles.FireDiscarded`。

    // ── ★ v0.2.1240：这几件遗物的效果**要不要我们手动补**，统一在这里回答 ────────────
    //
    // · 烫嘴可可 `VeryHotCocoa.AfterSideTurnStart`：和「佩尔之泪 / 吊灯」**同一个形状**
    //   （`AfterSideTurnStart` + `participants.Contains(Owner.Creature)`）⇒ 反编译实证它们是
    //   **真的会跑到**的（见 `BossRelicSuppressPaelsTearsPatch` 的注释：「影子玩家是合法 Player，
    //   遗物钩子照收」）。可它到账的时点在她回合开始**之后**，而计划是在**玩家回合**就排完的
    //   （那时 `pcs.Energy` 只有预算值），而且 `pcs.Energy = …` 那行会把它盖掉 ⇒ **不能靠它**。
    //   ⇒ 由 `PrepareTurn` 把 +4 直接算进第 1 回合预算，并用
    //   `BossRelicSuppressVeryHotCocoaPatch` 把原版那条压掉（**保证恰好一次**）。
    // · 带刺手甲 `ModifyMaxEnergy`：走 `Hook.ModifyMaxEnergy`（遍历所有监听者）⇒ **会自动生效**
    //   （`pcs.MaxEnergy` 里就能读到 +1）。但华丽猎的能量是**写死**的（`PrepareTurn` 里那张表
    //   会覆盖 `relicEnergy`）⇒ 也要自己算进表里，否则面板/计划看不到这 +1。
    // · 带刺手甲 `TryModifyEnergyCostInCombat`：正常应该由原版钩子直接把速行者顶到 3 费
    //   （`Hook.ModifyEnergyCostInCombat` 也是遍历所有监听者、**没有 participants 过滤**）。
    //   可同类坑踩过不止一次（`BorrowedTimePower` 那条对影子玩家的剧本手牌就没生效），
    //   所以 `GrandFinaleSilentBrain.CostOf` 里加了一道**幂等的**兜底：
    //   原版没加就补到「不含全局修正的价 + 1」，原版加了就原样采用（绝不会有 4 费）。

    /// <summary>
    /// 她身上有没有这件遗物（按 `RelicModel.Id.Entry` 认）。
    /// 原版遗物钩子对影子玩家**时灵时不灵**（见上面的清单）⇒ 能量表/费用表都按遗物表自己记账。
    /// </summary>
    public static bool OwnsRelic(Monsters.CharBossMonster? boss, string entry)
    {
        try
        {
            var relics = boss?.Shadow?.Relics;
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

    /// <summary>
    /// ★★ v0.2.1240：**她第 N 回合的能量**（唯一权威，`PrepareTurn` 与 `GrandFinaleSilentBrain`
    /// 的「保留到下回合」预测都调这里，避免两处各写一份再走偏）。
    ///
    /// ★★★ v0.2.1283（用户 2026-12-15：「那改成她每回合抽 4 吧。把**烫嘴可可**换成**佩尔之血**
    ///   （每回合多抽 1），把**带刺手甲**换成**贤者之石**，在贤者之石后面加上**灯笼**」）：
    ///     · 基础 **2** = 角色起始 3 − 涅奥的祝福 1；
    ///     · **带刺手甲 `SPIKED_GAUNTLETS`**：每回合 +1；
    ///     · **烫嘴可可 `VERY_HOT_COCOA`**：第 1 回合 +4。
    ///   ⇒ **第 1 回合 7、第 2 回合起 3**（v0.2.1287 由「佩尔之血/贤者之石/灯笼」那套整组回退而来）。
    /// </summary>
    public static int EnergyForTurn(Monsters.CharBossMonster? boss, int turn)
    {
        int energy = 2;                                              // 3 − 涅奥祝福 1
        if (OwnsRelic(boss, "SPIKED_GAUNTLETS")) energy += 1;         // 带刺手甲：每回合 +1
        if (turn <= 1 && OwnsRelic(boss, "VERY_HOT_COCOA")) energy += 4;   // 烫嘴可可：第 1 回合 +4
        return energy;
    }

    /// <summary>现在这一场是不是「华丽猎」（按 Boss 身上钉住的变体 Key 判，最稳）。</summary>
    public static bool IsGrandFinale(Monsters.CharBossMonster? boss)
    {
        try
        {
            if (boss == null) return false;
            // ① 造怪时钉下的变体身份（最权威）
            if (string.Equals(boss.SpawnVariantKey, "SILENT_GRAND_FINALE", StringComparison.Ordinal)) return true;
            // ② 兜底：这一幕的特殊效果就是「本能反应」⇒ 一定是华丽猎
            //    （`SpawnVariantKey` 在某些时序里还没钉上，v0.2.1064 实测踩过）
            return boss.Def?.SpecialPowerForAct(boss.ActIndex) == typeof(Powers.InstinctReactionPower);
        }
        catch { return false; }
    }

    /// <summary>
    /// 建卡组那一刻对**单张牌**做的处理（由 `ShadowPlayerFactory.Attach` 调；不是华丽猎就什么都不做）：
    ///   · 「速行者」天生成升级版（速行者+）；
    ///   · 「华丽收场」附魔**王室认证**（`ROYALLY_APPROVED`）。
    /// </summary>
    public static void PrepareCard(MegaCrit.Sts2.Core.Models.CardModel? card, Monsters.CharBossMonster? boss)
    {
        if (card == null || !IsGrandFinale(boss)) return;

        string entry;
        try { entry = card.Id.Entry; } catch { return; }

        if (entry == "SPEEDSTER")
        {
            try
            {
                if (!card.IsUpgraded) card.UpgradeInternal();
                Logger.Log("[CharBoss] 华丽猎：卡组里的「速行者」是升级版（速行者+）");
            }
            catch (Exception e) { Logger.Log("[CharBoss] 华丽猎：升级速行者失败: " + e.Message); }
            return;
        }

        if (entry == "GRAND_FINALE")
        {
            try
            {
                var enchType = ModelLookup.EnchantmentTypeByEntry("ROYALLY_APPROVED");
                var enchId = enchType == null ? null : ModelDb.GetId(enchType);
                var ench = enchId == null ? null : ModelDb.GetById<EnchantmentModel>(enchId);
                if (ench != null)
                {
                    card.EnchantInternal(ench.ToMutable(), 1m);
                    Logger.Log("[CharBoss] 华丽猎：卡组里的「华丽收场」附魔「王室认证」（ROYALLY_APPROVED）");
                }
                else
                {
                    Logger.Log("[CharBoss] 华丽猎：附魔 ROYALLY_APPROVED 找不到 ⇒ 华丽收场按原始版本");
                }
            }
            catch (Exception e) { Logger.Log("[CharBoss] 华丽猎：附魔华丽收场失败: " + e.Message); }
            return;
        }

        // ★★★ v0.2.1246（用户：「**降级谋杀**，进阶 9 改为升级谋杀、连续反弹和投掷匕首」）：
        //   谋杀从「全难度升级」改成**默认未升级**（反编译 `Murder.OnUpgrade` 只有
        //   `EnergyCost.UpgradeBy(-1)` ⇒ 未升级 **3 费**、升级 **2 费**，伤害公式不变）。
        //   v0.2.1066 那条「所有难度都升级」在这里**删掉**，升级改由
        //   `BossDefs.CardBosses → SILENT_GRAND_FINALE` 的 `AscensionUpgrades (9, typeof(Murder))` 决定
        //   （进阶 9 起才是谋杀+）。留这段注释只为记住判断是怎么变的，别再写回来。
    }

    // ── ★★★ v0.2.1249 / v0.2.1250 / v0.2.1251：她打出「华丽收场」⇒ **三张小刀进所有玩家的弃牌堆** ──
    //    （**恐惧模式**：改成进 **抽牌堆的随机位置**）
    //
    // 用户 2026-12-14 口径（逐字，写进特殊效果的正文里）：
    //   「每当静默猎手打出华丽收场时，将三张小刀加入所有玩家的弃牌堆。」
    // 用户 2026-12-14 追加（v0.2.1250）：
    //   「恐惧模式改一下：……每当静默猎手打出华丽收场时，将三张小刀加入所有玩家的**抽牌堆**……
    //     即**恐惧模式下这三张小刀改为塞在抽牌堆**」
    // 用户 2026-12-14 更正（v0.2.1251）：
    //   「**不是抽牌堆顶，是抽牌堆的随机位置**」⇒ 恐惧模式落点从 `Top` 改成 **`Random`**。
    //
    // 落点：`CharBossMonster.PlayOne` 里那一手**结算完之后**（紧跟 `SneakyOnBossAttack` 那一句），
    //   那里已经知道「刚打的是哪张牌」（`SafeEntryOf(play.Card)`）。
    // 口径：
    //   · 「所有玩家」= `Core.BossLockOn.RealPlayers(combat)` ⇒ **所有真人玩家**（联机里没被锁定的
    //     那几位也有份 —— 与「本能反应」的单体口径不同，用户这里点名「所有玩家」）；影子玩家不算；
    //   · 小刀 = 原版 `MegaCrit.Sts2.Core.Models.Cards.Shiv`（`SHIV`）的 canonical 模型，
    //     走原版管线 `combat.CreateCard(canonical, player)` +
    //     `CardPileCmd.AddGeneratedCardToCombat(card, pile, null, position)`
    //     （`creator` 传 **null** = 怪物塞牌的语义，和 `IroncladRagePower` 那条一致 ⇒ 不会误触发
    //     「你生成了一张牌」类的玩家侧钩子；牌进谁的牌堆看 `card.Owner`）；
    //   · 牌堆与落点（反编译 `CardPileCmd.AddGeneratedCardToCombat(card, PileType, Player? creator,
    //     CardPilePosition position = CardPilePosition.Bottom)`，而 `CardPileCmd.Add` 里
    //     `Bottom => -1` / `Top => 0` / `Random => RunState.Rng.Shuffle.NextInt(pile.Cards.Count + 1)`）：
    //       – 普通模式：`PileType.Discard` + `Bottom`（v0.2.1249 的老行为，一个字节不变）；
    //       – 恐惧模式：`PileType.Draw` + **`Random`**（v0.2.1251）⇒ 三张**各自独立**随机插进抽牌堆，
    //         下标范围 `0 ~ 当前张数`，循环里逐张调用 ⇒ 第 2、3 张按**插入后的新张数**取模；
    //         随机源是原版自己的 `RunState.Rng.Shuffle`（见下面那段「联机确定性」）；
    //   · 数量写死 **3**（`ShivsPerGrandFinale`）—— 恐惧模式**只换牌堆、不多给**
    //     （用户 2026-12-14：「**恐惧模式不再升级华丽收场**」，见 `BossDefs` 里删掉的 `DreadUpgrades`）；
    //   · 判据全是同步量（`DreadMode.IsActive` / 谁的牌堆 / 几张）⇒ 联机两端一致。
    // 联机确定性（v0.2.1251 为什么要 `Random` 而不是自己抽随机数）：
    //   `Random` 的消费点在**原版** `CardPileCmd.Add` 里 —— `card.Owner.RunState.Rng.Shuffle.NextInt(张数+1)`：
    //     · `Rng.Shuffle` 是 `RunRngSet` 里的**共享带计数器**随机流（整局所有玩家同一条 `RunState` ⇒ 同一条流，
    //       状态随存档 `ToSerializable` 序列化），既不是 `Rng.Chaotic`（本机墙钟种子）也不是 `System.Random`；
    //     · 每张牌**恰好消耗 1 次** `NextInt`，调用顺序完全由同步量决定（玩家列表顺序、每人 3 张、
    //       只按 `IsInProgress` / 存活 / 是不是影子玩家跳过）⇒ 两端逐次对齐、计数器不偏差；
    //     · 原版自己就这么用（`BiiigHug`（大～抱抱）/ `FuneraryMask`（送葬面具）/ `Noisebot` 的塞牌全是
    //       `PileType.Draw` + `CardPilePosition.Random`），本模组 `BossSnakeFormPower`（v0.2.923）也已照抄这条；
    //     · 我们自己**一行随机数都不抽**（没有新增 `NextInt` 调用点 ⇒ 不会给任何既有随机流添乱）。
    //   ⚠ `AddGeneratedCardToCombat` 在战斗已结束时返回空数组、单张重载会下标越界
    //     （`IroncladRagePower` 那份注释踩过）⇒ 先查 `CombatManager.Instance.IsInProgress`，
    //     并把 `IndexOutOfRangeException` 当成「战斗结算了」安静跳过。

    /// <summary>
    /// 她每打出一次「华丽收场」，每位玩家牌堆里进几张小刀
    /// （普通模式进弃牌堆底部、恐惧模式进抽牌堆的**随机位置**）。
    /// </summary>
    public const int ShivsPerGrandFinale = 3;

    /// <summary>
    /// 她打出「华丽收场」⇒ 给**所有真人玩家**的弃牌堆（**恐惧模式：抽牌堆的随机位置**）
    /// 各加 <see cref="ShivsPerGrandFinale"/> 张小刀。
    /// 由 `CharBossMonster.PlayOne`（那一手结算完之后）调用；其它牌 / 其它 Boss 直接返回。
    /// </summary>
    public static async System.Threading.Tasks.Task GiveShivsAfterGrandFinaleAsync(
        Monsters.CharBossMonster? boss, string? entry)
    {
        try
        {
            if (boss == null) return;
            if (!string.Equals(entry, "GRAND_FINALE", StringComparison.Ordinal)) return;
            if (!IsGrandFinale(boss)) return;

            var combat = boss.CombatState;
            if (combat == null) return;

            var canonical = ModelDb.GetById<CardModel>(ModelDb.GetId(typeof(Shiv)));
            if (canonical == null)
            {
                Logger.Log("[CharBoss] 华丽猎：取不到「小刀」的模型 ⇒ 华丽收场不派小刀");
                return;
            }

            // ★ v0.2.1251（用户 2026-12-14 更正：「**不是抽牌堆顶，是抽牌堆的随机位置**」）：
            //   恐惧模式这三张小刀不再固定插「顶」，改成**每张各自独立随机**插进抽牌堆。
            //   判据仍是同步量（`DreadMode.IsActive`）；随机**不是我们自己抽的** —— 直接把原版枚举
            //   `CardPilePosition.Random` 交给原版管线，`CardPileCmd.Add` 里它就是
            //   `card.Owner.RunState.Rng.Shuffle.NextInt(pile.Cards.Count + 1)`
            //   ⇒ 下标范围正好 `0 ~ 当前张数`；循环里逐张调用 ⇒ 后两张按**插入后的新张数**取模。
            //   `Rng.Shuffle` 是 `RunRngSet` 的共享带计数器随机流（整局一条、随存档序列化），
            //   每张恰好消耗 1 次、消费顺序全是同步量 ⇒ 联机两端落点一致（不碰 `Rng.Chaotic`）。
            bool dread = DreadMode.IsActive;
            var pile = dread
                ? MegaCrit.Sts2.Core.Entities.Cards.PileType.Draw
                : MegaCrit.Sts2.Core.Entities.Cards.PileType.Discard;
            // 恐惧模式：`Random` ⇒ 随机位置；普通模式保持老行为（`Bottom => -1`，弃牌堆末尾）。
            var position = dread
                ? MegaCrit.Sts2.Core.Entities.Cards.CardPilePosition.Random
                : MegaCrit.Sts2.Core.Entities.Cards.CardPilePosition.Bottom;
            string pileName = dread ? "抽牌堆" : "弃牌堆";

            int players = 0, given = 0, skipped = 0;
            // ★ v0.2.1606：`AddGeneratedCardToCombat` 的返回值（每张一条）留着给原版的「塞牌」展示用
            //   （`CardCmd.PreviewCardPileAdd` 要 `CardPileAddResult`，里面有 success 与落地牌堆）。
            var previewResults = new List<MegaCrit.Sts2.Core.Entities.Cards.CardPileAddResult>();
            // 恐惧模式逐人记落点（日志要「P#12 → 12/7/3，抽牌堆 23」）。
            //   记的是**插入当时**的下标：后面再插会把它挤到别处，但那一刻它确实落在这一位。
            var placement = new List<string>();
            foreach (var player in BossLockOn.RealPlayers(combat))
            {
                if (player?.Creature == null || !player.Creature.IsAlive) continue;
                if (player.Creature.Monster != null) continue;          // 影子玩家不算「玩家」
                players++;
                var seats = new List<string>(ShivsPerGrandFinale);
                int pileCountAfter = -1;
                for (int i = 0; i < ShivsPerGrandFinale; i++)
                {
                    try
                    {
                        if (!MegaCrit.Sts2.Core.Combat.CombatManager.Instance.IsInProgress) { skipped++; break; }
                        var card = combat.CreateCard(canonical, player);
                        if (card == null) { skipped++; seats.Add("×"); continue; }
                        var added = await MegaCrit.Sts2.Core.Commands.CardPileCmd.AddGeneratedCardToCombat(
                            card, pile, null, position);
                        given++;
                        try { if (added.success) previewResults.Add(added); } catch { /* 纯展示 */ }
                        if (dread)
                        {
                            // 落点只为日志：`success == false`（被「不加入牌堆」类钩子拦下）就记 ×。
                            seats.Add(added.success ? PileIndexOf(card).ToString() : "×");
                            if (added.success) pileCountAfter = PileCount(card);
                        }
                    }
                    catch (IndexOutOfRangeException)
                    {
                        skipped++;      // 战斗在循环中途结算了（原版返回空数组）——不是错误
                        break;
                    }
                    catch (Exception e)
                    {
                        skipped++;
                        Logger.Log($"[CharBoss] 华丽猎：给玩家 {player.NetId} 的{pileName}塞小刀失败: " +
                                   e.GetType().Name + ": " + e.Message);
                    }
                }
                if (dread)
                {
                    placement.Add($"P#{player.NetId} → " +
                                  (seats.Count == 0 ? "—" : string.Join("/", seats)) +
                                  $"，抽牌堆 {pileCountAfter}");
                }
            }

            // 日志：恐惧模式报每个人的落点（用户口径），普通模式保持 v0.2.1249 的老口径。
            string extra = placement.Count > 0
                ? "（随机位置：" + string.Join("；", placement) + "）"
                : $"（{players} 名真人，共 {given} 张）";
            Logger.Log($"[CharBoss] 华丽猎：她打出【华丽收场】⇒ 给所有玩家{pileName}各 " +
                       $"{ShivsPerGrandFinale} 张小刀{extra}" +
                       (skipped > 0 ? $"，跳过 {skipped} 张（战斗已结算）" : string.Empty));

            // ★★★ v0.2.1606（用户 2026-12-24：「塞的那三张小刀缺了个展示后飞到抽牌堆/弃牌堆/手牌的动画」）：
            //   改用原版 **`CardCmd.PreviewCardPileAdd(结果, …)`** —— 那才是「怪物塞牌」的展示：
            //   牌先居中亮出来（`isAddingCardsToPile: true`），再**飞进它落地的那个牌堆**。
            //   v0.2.1604 那条走的是 `BossCardPreview.ShowAsync`（= `CardCmd.Preview` + 掐掉飞行动画，
            //   因为那是给「展示副本、不能留在玩家牌堆」的场合用的）⇒ 展示完就地消失，没有飞行。
            //   现在用的是**真牌**（上面刚塞进堆的那三张），`IsMine` 由原版自己判（多人只亮本机那份）。
            try
            {
                if (previewResults.Count > 0)
                {
                    MegaCrit.Sts2.Core.Commands.CardCmd.PreviewCardPileAdd(
                        previewResults, 1.2f,
                        MegaCrit.Sts2.Core.Nodes.CommonUi.CardPreviewStyle.HorizontalLayout);
                    Logger.Log($"[CharBoss] 华丽猎：用原版「塞牌」预览把 {previewResults.Count} 张小刀亮出来" +
                               "（展示完会飞进落地的牌堆）");
                }
            }
            catch (Exception e)
            {
                Logger.Log("[CharBoss] 华丽猎：展示小刀失败（不影响结算）: " + e.Message);
            }
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 华丽猎：华丽收场派小刀异常（不影响战斗）: " + e.Message);
        }
    }

    /// <summary>
    /// 这张牌现在落在它所在牌堆的第几位（取不到就 -1）。**只用于日志**，不参与任何结算。
    /// </summary>
    private static int PileIndexOf(CardModel? card)
    {
        try
        {
            var cards = card?.Pile?.Cards;
            if (cards == null || card == null) return -1;
            for (int i = 0; i < cards.Count; i++)
            {
                if (ReferenceEquals(cards[i], card)) return i;
            }
            return -1;
        }
        catch { return -1; }
    }

    /// <summary>这张牌所在牌堆现在的张数（取不到就 -1）。**只用于日志**。</summary>
    private static int PileCount(CardModel? card)
    {
        try { return card?.Pile?.Cards.Count ?? -1; }
        catch { return -1; }
    }
}