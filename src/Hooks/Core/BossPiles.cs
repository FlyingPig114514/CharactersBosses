using System;
using System.Collections.Generic;
using System.Linq;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;

namespace CharacterBosses.Core;

/// <summary>
/// Boss 自己的牌堆操作。
///
/// 为什么不用原版的 <c>CardPileCmd.Draw</c> / <c>Shuffle</c>：那些会走「本地玩家」的动画与 UI 路径，
/// 而 Boss 的牌堆挂在影子 Player 上、没有对应的界面节点。这里直接操作 <see cref="CardPile"/> 的
/// internal 增删（<c>silent: true</c>），只动数据不出动画。
/// </summary>
public static class BossPiles
{
    /// <summary>把手牌全部丢进弃牌堆（回合结束时用）。</summary>
    public static void DiscardHand(PlayerCombatState pcs)
    {
        foreach (var card in pcs.Hand.Cards.ToList())
        {
            pcs.Hand.RemoveInternal(card, true);
            pcs.DiscardPile.AddInternal(card, -1, true);
        }
    }

    /// <summary>
    /// 把手里**除 token 小刀以外**的牌丢掉。
    ///
    /// 为什么单独留一手：静默猎手的剧本每回合会重建手牌，而「袖里乾坤」是在**玩家回合**里
    /// 往她手上塞 3 张小刀的 —— 照原样清空就白塞了（用户设计里那 3 张是要打出来的）。
    /// </summary>
    public static void DiscardHandExceptTokens(PlayerCombatState pcs)
    {
        foreach (var card in pcs.Hand.Cards.ToList())
        {
            if (ShivPlays.IsShiv(card)) continue;
            pcs.Hand.RemoveInternal(card, true);
            pcs.DiscardPile.AddInternal(card, -1, true);
        }
    }

    /// <summary>抽 N 张；抽牌堆空了就先把弃牌堆洗回去。</summary>
    public static void Draw(PlayerCombatState pcs, int count, Monsters.CharBossMonster? boss = null)
    {
        for (int i = 0; i < count; i++)
        {
            if (pcs.DrawPile.IsEmpty) Reshuffle(pcs, boss);
            if (pcs.DrawPile.IsEmpty) return;

            var card = pcs.DrawPile.Cards[0];
            pcs.DrawPile.RemoveInternal(card, true);
            pcs.Hand.AddInternal(card, -1, true);
        }
    }

    /// <summary>
    /// 把弃牌堆洗回抽牌堆。
    /// ★ v0.2.1250（用户 2026-12-14「另外把那个洗牌获得力量删了」）：这里原来会照会一声
    ///   `InstinctReactionPower.OnSheShuffled(boss)`（华丽猎洗一次牌 +1 力量）—— **那一整条效果已删除**，
    ///   现在洗完什么都不做。`boss` 参数**故意保留不动**：它还有别的用途、也有老调用点在传，
    ///   为了不牵连签名，这里只是不再用它。
    /// ★★★ v0.2.1255（用户 2026-12-14）：「**让华丽收场在她洗牌后在抽牌堆顶部**」——
    ///   洗完把 `GRAND_FINALE` 挪到**下标 0（堆顶）**（只有「它在弃牌堆、被这一洗洗进抽牌堆」
    ///   这一种情况；它若在手牌/已经退场则牌堆里根本没有它，天然不受影响）。见方法体里的注释。
    /// </summary>
    private static void Reshuffle(PlayerCombatState pcs, Monsters.CharBossMonster? boss = null)
    {
        foreach (var card in pcs.DiscardPile.Cards.ToList())
        {
            pcs.DiscardPile.RemoveInternal(card, true);
            pcs.DrawPile.AddInternal(card, -1, true);
        }

        // ── ★★★ v0.2.1255（用户 2026-12-14 口径，逐字）────────────────────────────
        //   「**让华丽收场在她洗牌后在抽牌堆顶部**（当然，如果你打出了过量的攻击牌导致她的
        //     华丽没有打出，下回合自然就还是保留在手牌）」
        //
        //   落点就是这里（洗牌那一刻）：**只有「华丽收场原本在弃牌堆、被这一洗洗进抽牌堆」**
        //   这一种情况才挪顶；它若在手牌（保留）就根本不在弃牌堆里 ⇒ 天然不受影响。
        //
        //   为什么这是必要的（实机 mod_log 20:07:06 那一场，正是用户图 5 的那一局）：
        //     回合 2 她打出了华丽收场 ⇒ 它进弃牌堆；回合 3 起手抽牌时抽牌堆已经空了
        //     ⇒ `Reshuffle` 把 17 张弃牌堆原序洗回来，**没有按设计表重排**
        //     （`OrderDrawPile` 在本回合 `PrepareTurn` 开始、抽牌堆还是 0 张的时候就跑过了，
        //       `cards.Count <= 1` 直接 return）⇒ 华丽收场沉在倒数第 2 位；
        //     于是抽牌堆磨到 6 张（图 5）时她手里**只有杂技、没有华丽收场** ⇒ 「凑」不起来。
        //     挪到堆顶以后：起手那 3 张 / 下一次「本能反应」的 1 张就能拿到它。
        //
        //   ★ 顺带（同一处、同一个根因）：**洗完先按设计表 + 尾段锚定重排一次**再挪顶。
        //     没有这一步的话，只要这一局发生过「回合中途洗牌」，抽牌堆就再也回不到设计表顺序 ——
        //     用户在 ④ 里的那套推理（「杂技放倒数第七 ⇒ 只要抽到它就说明抽牌堆中的牌 ≤ 6 了，
        //     然后打杂技抽上来后空翻/投掷匕首/早有准备，肯定能凑出来」）**前提正是抽牌堆是设计表顺序**。
        //     模拟实证（`.tmp\sly-v1255-sim.py` 的「实机洗牌模型」那半张表，200 条随机节奏 × 14 回合）：
        //       · 洗牌不重排（v0.2.1254 的行为）⇒ `P∈0~6 且华丽在手` 只有 **80.1% / 81.1%**（两个种子）
        //         —— 历史表里的 99.7% 是「洗牌时按设计表排序」这个**不保真**的模型算出来的；
        //       · 洗完重排 + 置顶 ⇒ **97.4% / 99.2%**（与旧模型数一致）。
        //     ⇒ 这一步是把用户那句话变成「在任何工况下都成立」，不是为了放水（窗口仍是 0~6）。
        //
        //   纯确定性（只按 `Id.Entry` 认牌、没有任何随机数）⇒ 联机两端算出同一个位置。
        try
        {
            if (GrandFinaleSilentScript.IsGrandFinale(boss) && pcs.DrawPile.Cards.Count > 1)
            {
                OrderDrawPile(pcs, GrandFinaleSilentScript.DrawOrder(),
                              GrandFinaleSilentScript.TailTemplateCount);
            }
        }
        catch (Exception e) { Log("洗牌后按设计表重排失败（不影响牌局）: " + e.Message); }

        try
        {
            foreach (var card in pcs.DrawPile.Cards.ToList())
            {
                string entry;
                try { entry = card?.Id.Entry ?? string.Empty; } catch { continue; }
                if (!string.Equals(entry, "GRAND_FINALE", StringComparison.Ordinal)) continue;

                int at = -1;
                var cards = pcs.DrawPile.Cards;
                for (int i = 0; i < cards.Count; i++)
                {
                    if (ReferenceEquals(cards[i], card)) { at = i; break; }
                }
                if (at <= 0) break;                      // 已经在顶部（0）⇒ 不动
                pcs.DrawPile.RemoveInternal(card!, true);
                pcs.DrawPile.AddInternal(card!, 0, true);
                Log($"华丽猎洗牌 ⇒ 把【华丽收场】放到抽牌堆顶部（原本在第 {at} 位，"
                    + $"洗完共 {pcs.DrawPile.Cards.Count} 张）");
                break;
            }
        }
        catch (Exception e) { Log("洗牌后给【华丽收场】挪顶失败（不影响牌局）: " + e.Message); }
    }

    // ── 2026-12-03（华丽猎重做成真牌堆 Boss）新增的三个操作 ─────────────────────

    /// <summary>
    /// 把手牌丢进弃牌堆，但**带「保留」关键字的牌留下**（原版回合结束的弃手牌也是这个规则）。
    ///
    /// 为什么要单独一个版本：华丽猎的「华丽收场」没打出去时要留在手里（用户 2026-12-03 口径），
    /// 而 `PrepareTurn` 开头那句 `DiscardHand` 会把它一起丢掉。其它 Boss 仍走原来的
    /// <see cref="DiscardHand"/>，一个字节不变。
    /// </summary>
    public static void DiscardHandKeepingRetain(PlayerCombatState pcs, out int keptCount,
        Monsters.CharBossMonster? boss = null)
    {
        keptCount = 0;
        // ★★★ v0.2.1295：v0.2.1289 加的「她身上有 `RetainHandPower` ⇒ 整手都不弃」**已删除**。
        //   为什么撤：v0.2.1295 把「独门技术」放回她牌组（尾段下标 19），而它打出去会挂原版
        //   `RetainHandPower`（本回合保留你的手牌）。整场模拟把这条照实建模后，
        //   「0~6 一定华得出来」从 **100.00% 掉到 99.45%**（10 例失败，`.tmp\sly-v1309-diag.out.txt`）——
        //   留着垃圾在手里会让零件挤不进手牌。而且这条本来就几乎走不到：`RetainHandPower`
        //   在她的回合结束时就 `AfterSideTurnEnd` 到期，而丢手牌发生在她回合之后的 `PrepareTurn`。
        //   ⇒ 现在只认卡面上的「保留」关键字（华丽收场那一条），行为与模拟一致 = 100%。
        foreach (var card in pcs.Hand.Cards.ToList())
        {
            if (HasRetain(card)) { keptCount++; continue; }
            pcs.Hand.RemoveInternal(card, true);
            pcs.DiscardPile.AddInternal(card, -1, true);
        }
    }

    private static bool HasRetain(CardModel? card)
    {
        try { return card?.Keywords != null && card.Keywords.Contains(CardKeyword.Retain); }
        catch { return false; }
    }

    /// <summary>
    /// 按「丢弃优先级」丢掉手里**优先级最高**的那一张（0 = 永不丢），返回它的 entry。
    ///
    /// 用途：华丽猎的特殊效果「本能反应」（你每打出一张攻击牌，她丢 1 抽 1）。
    /// 平局按**手牌顺序**取靠前的那张（确定性 —— 多人局各端算出来的必须是同一张）。
    /// </summary>
    public static string DiscardOneByPriority(PlayerCombatState pcs, Func<string, int> priority)
    {
        try
        {
            var worst = WorstOf(pcs, priority);
            if (worst == null) return NoDiscardableMarker;

            string name;
            try { name = worst.Id.Entry; } catch { name = "?"; }
            pcs.Hand.RemoveInternal(worst, true);
            pcs.DiscardPile.AddInternal(worst, -1, true);
            return name;
        }
        catch (Exception e)
        {
            Log("按优先级丢牌失败: " + e.Message);
            return "?";
        }
    }

    /// <summary>
    /// 把她的抽牌堆按 <paramref name="order"/>（entry 表）排好 —— 下标越小越靠上（先抽到）。
    /// 表里没有的牌（小刀之类后生成的 token）排在最后，保持它们原来的相对顺序。
    ///
    /// ★★★ v0.2.1246：**按「entry + 第几次出现」逐张消费**，不再是「按 entry 建 rank 字典 + OrderBy」。
    ///   旧写法会让重复 entry（打击 ×2 / 防御 ×2）拿到同一个 rank、被排成**相邻两格**，
    ///   于是整串牌序与设计表错位（用户看到的「2 张打击放在一起了」）。根因/修法的完整推导见
    ///   方法体开头那段注释 —— 那是这个问题**唯一**的落点，别再改回 rank 字典。
    ///
    /// 用途：华丽猎的卡组顺序是**设计的一部分**（用户 2026-12-03：「这里的卡牌顺序也是
    /// 每次洗牌后洗入抽牌堆的顺序」）。每回合开始前调一次，就等价于「每次洗牌都按设计顺序」。
    ///
    /// ★★★ v0.2.1243 —— **尾段锚定**（<paramref name="tailCount"/> &gt; 0 时启用）：
    ///
    ///   **为什么非改不可（整场模拟 + 实机日志一起给的结论）**：
    ///     旧语义是「整堆按 23 张表排」。它成立的前提是**抽牌堆 = 整副牌的保序后缀**
    ///     —— 可实机里回合起手的 3 张 + 「本能反应」每张攻击牌再抽 1 张，会把抽牌堆往前推
    ///     K 张，于是「抽牌堆剩 P 张那一刻手里是谁」**并不由 P 决定**，而由「当时抽牌堆里
    ///     还剩哪些牌」决定。抽牌牌一旦在这一局早些时候被烧掉/被抽走进弃牌堆，
    ///     轮到 P=5/6 时抽牌堆底部就只剩垃圾 ⇒ 手里一张抽牌牌都没有 ⇒ **算术上必败**。
    ///     `.tmp\sly-grandfinale-feasibility.py` 的表 10/11/12 把这件事量化了：
    ///       旧语义 + v0.2.1242 机制 = 75.3%；加护栏/冻结以后 = 77.2%；**只换顺序最多 93.7%**。
    ///
    ///   **新语义**：把这副表**最后 <paramref name="tailCount"/> 格**当成「尾段模板」，
    ///   钉在**当前抽牌堆的最底部**（抽牌堆不足这么多张时，按模板的**最后 k 格**对齐）：
    ///     · 其余牌按设计表顺序码在模板上面；
    ///     · 模板里点名的那张牌如果不在抽牌堆里（在她手上/弃牌堆里），
    ///       该格就退化成「设计顺序最靠后的那张」（= 最垃圾的牌）补，尽量不打乱别的牌位。
    ///   ⇒ 抽牌堆一旦被磨到 ≤ <paramref name="tailCount"/> 张，底部就**一定**是模板
    ///     ⇒ 静态表证过的 P=1~6 六格逐格成立（见 `GrandFinaleSilentScript.DrawOrder` 的注释）。
    ///
    ///   纯确定性（只吃「抽牌堆里有哪些牌」+ 写死的模板表）⇒ **联机两端算出来完全一致**。
    /// </summary>
    public static void OrderDrawPile(PlayerCombatState pcs, IReadOnlyList<string> order, int tailCount = 0)
    {
        try
        {
            if (order == null || order.Count == 0) return;

            var cards = pcs.DrawPile.Cards.ToList();
            if (cards.Count <= 1) return;

            // ═══════════════════════════════════════════════════════════════════
            // ★★★ v0.2.1246（用户：「目前她抽牌堆牌的顺序似乎和我刚刚给你的不完全一样
            //   （比如 **2 张打击放在一起了**）」）—— **重复 entry 的根因与修法**：
            //
            //   旧写法（v0.2.1243 以前一直是这样）：
            //     <code>
            //     var rank = new Dictionary&lt;string,int&gt;();
            //     for (int i = 0; i &lt; order.Count; i++)
            //         if (!rank.ContainsKey(order[i])) rank[order[i]] = i;   // ← 只记**第一次**出现的下标
            //     var wanted = cards.OrderBy(RankOf).ToList();               // ← 稳定排序
            //     </code>
            //   她的设计表里有**两个重复 entry**（`STRIKE_SILENT` 在第 7 / 11 格、`DEFEND_SILENT`
            //   在第 19 / 20 格）。`rank` 只记住第一次，于是：
            //     · 两张「打击」拿到**同一个 rank = 7** ⇒ `OrderBy` 把它们排成**相邻两格**（7、8），
            //       表里第 11 格那张打击被拉上来，原本第 8~11 格（连续反弹 / 中和 / 谋杀 / 打击）
            //       整体后移一格；
            //     · 两张「防御」同理挤到 19、20 里靠前的位置，把「早有准备 / 逃脱计划」的顺序也顶歪。
            //   ⇒ 玩家看到的「顺序和设计表不完全一样 / 2 张打击放在一起」就是这一条，**不是洗牌**。
            //
            //   新写法：**按「entry + 第几次出现」逐张消费** —— 设计表逐格点名，同一 entry 第 1 次
            //   出现取堆里的第 1 个实例、第 2 次出现取第 2 个实例，于是 23 格能**逐位**对上
            //   （表里的重复牌本来就分放在两处）。纯确定性（只吃「堆里有哪些牌」+ 写死的表）
            //   ⇒ 联机两端算出来仍然完全一致；用**下标**而不是 `HashSet<CardModel>`，
            //   避免 `CardModel` 万一重写 Equals 时两张同名牌被当成同一张。
            // ═══════════════════════════════════════════════════════════════════
            var slots = new Dictionary<string, List<int>>(StringComparer.Ordinal);
            for (int i = 0; i < cards.Count; i++)
            {
                string e;
                try { e = cards[i]?.Id.Entry ?? string.Empty; } catch { e = string.Empty; }
                if (!slots.TryGetValue(e, out var list)) slots[e] = list = new List<int>();
                list.Add(i);
            }

            var cursor = new Dictionary<string, int>(StringComparer.Ordinal);
            var consumed = new bool[cards.Count];
            var wanted = new List<CardModel>(cards.Count);
            for (int i = 0; i < order.Count; i++)
            {
                string want = order[i];
                if (!slots.TryGetValue(want, out var list)) continue;
                cursor.TryGetValue(want, out int at);
                if (at >= list.Count) continue;          // 这一格点名的牌堆里已经没有了（被烧掉 / 在手牌）
                cursor[want] = at + 1;
                int idx = list[at];
                consumed[idx] = true;
                wanted.Add(cards[idx]);
            }
            // 设计表里没点名的牌（小刀之类后生成的 token）：按它们**原来在堆里的相对顺序**排在最后
            for (int i = 0; i < cards.Count; i++)
                if (!consumed[i]) wanted.Add(cards[i]);

            // ★ v0.2.1243：尾段锚定
            if (tailCount > 0)
            {
                int tpl = Math.Min(tailCount, order.Count);        // 模板长度（她的牌序 = 7）
                int k = Math.Min(cards.Count, tpl);                // 底段这次真正能占几格
                if (k > 0)
                {
                    var remaining = new List<CardModel>(wanted);
                    var bottom = new List<CardModel>(k);
                    // ① ★★★ v0.2.1275：**模板整表**逐格点名（以前是「只取模板**最后 k 格**」）——
                    //    缺的格子**跳过、不留空**（剩下的模板牌往前压紧）。
                    //
                    //    实机实证（`mod_log.txt` 21:45:18，用户「抽牌堆中牌数量不大于 6 却华不出来」的
                    //    那一手）：抽牌堆 6 张、手里 `[GRAND_FINALE,SUCKER_PUNCH,UNTOUCHABLE,ACROBATICS]`
                    //    ≡ 模板 7 格里「杂技」在她手上、**「投掷匕首」在 11 张的弃牌堆里**。
                    //    旧写法直接把模板最后 6 格搬下来 ⇒ `[BACKFLIP, (投掷匕首缺 → 垃圾), DEFEND, DEFEND,
                    //    PREPARED, ESCAPE_PLAN]`，堆顶 3 张 = 后空翻 + 两张垃圾；她打杂技(净 3)只能抽到
                    //    后空翻(净 2) ⇒ **最多 3+2 = 5 < 6，算术上必败**。
                    //    压紧以后底段 = `[BACKFLIP, DEFEND, DEFEND, PREPARED, ESCAPE_PLAN, 垃圾]`
                    //    ⇒ 杂技抽到 后空翻 + 2 垃圾 → 后空翻(2) 抽到 早有准备 → 早有准备(1)
                    //    ⇒ **3+2+1 = 6 正好抽空**（`TryFindExactChain` 深度 3 就能搜到）。
                    //    纯确定性（只按 `Id.Entry` 认牌）⇒ 联机两端仍是同一个顺序；窗口还是一刀没放宽（0~6）。
                    for (int i = order.Count - tpl; i < order.Count && bottom.Count < k; i++)
                    {
                        string want = order[i];
                        int hit = -1;
                        for (int j = 0; j < remaining.Count; j++)
                        {
                            string e;
                            try { e = remaining[j]?.Id.Entry ?? string.Empty; } catch { e = string.Empty; }
                            if (string.Equals(e, want, StringComparison.Ordinal)) { hit = j; break; }
                        }
                        if (hit < 0) continue;                       // 缺这张 ⇒ 跳过（不留空，后面的往前提）
                        bottom.Add(remaining[hit]);
                        remaining.RemoveAt(hit);
                    }
                    // ② 还没填满的格子用「设计顺序最靠后」的那几张补（= 最垃圾的牌），
                    //    并且压在底段**最后**（最晚才被抽到 ⇒ 尽量不挡凑华丽的链）。
                    while (bottom.Count < k && remaining.Count > 0)
                    {
                        bottom.Add(remaining[remaining.Count - 1]);
                        remaining.RemoveAt(remaining.Count - 1);
                    }
                    var anchored = new List<CardModel>(remaining);
                    anchored.AddRange(bottom);
                    if (anchored.Count == wanted.Count) wanted = anchored;
                }
            }

            bool same = true;
            for (int i = 0; i < cards.Count && same; i++)
                if (!ReferenceEquals(cards[i], wanted[i])) same = false;
            if (!same)
            {
                foreach (var card in wanted) pcs.DrawPile.RemoveInternal(card, true);
                foreach (var card in wanted) pcs.DrawPile.AddInternal(card, -1, true);
                Log($"抽牌堆已按设计顺序排好（{wanted.Count} 张{(tailCount > 0 ? "，尾段锚定" : string.Empty)}）：" +
                    $"[{string.Join(",", wanted.Select(c => SafeEntry(c)))}]");
            }

            // ★★★ v0.2.1246（用户：「2 张打击放在一起了」）：**真实 entry 序列 + 与设计表逐位比对**。
            //   以前只有「排好顺序」那一行里塞了整串 entry，而且**没排序时直接 return、什么都不打** ——
            //   于是「到底排成什么样」在日志里根本没得看，这次加三行固定诊断（每回合最多三行）：
            //     ① 与设计表逐位比对的命中数（整堆 23 张时 = 23/23 才算对）；
            //     ② 抽牌堆**前 12 张**的真实 entry（= 先抽到的 12 张）；
            //     ③ 抽牌堆**后 9 张**的真实 entry（= 尾段锚定那一段，凑华丽的窗口）。
            LogComparison(wanted, order, tailCount);
        }
        catch (Exception e)
        {
            Log("排抽牌堆失败: " + e.Message);
        }
    }

    /// <summary>
    /// ★ v0.2.1246：把「实际抽牌堆」与「设计表」**逐位**比对并打日志（前 12 / 后 9 的真实 entry 序列）。
    ///
    /// 口径：
    ///   · 抽牌堆张数 = 设计表长度（战斗第 1 回合、或刚好洗完一整轮）⇒ **整表逐位**比对，命中数应等于张数；
    ///   · 张数更少（打到一半）⇒ 只比**尾段**（`tailCount` 格），因为尾段锚定承诺的就是「底部那几格」；
    ///   · 多出来的 token 牌（小刀等表外的牌）不参与比对，但会出现在「前 12 / 后 9」里。
    /// 全部包在 try/catch 里 —— 诊断失败绝不影响排序本身。
    /// </summary>
    private static void LogComparison(List<CardModel> wanted, IReadOnlyList<string> order, int tailCount)
    {
        try
        {
            if (wanted.Count == 0) return;

            string actual(int i) => SafeEntry(wanted[i]);

            int n, offset, designOffset;
            bool wholePile = wanted.Count >= order.Count;
            if (wholePile)
            {
                n = order.Count;
                offset = 0;
                designOffset = 0;
            }
            else
            {
                int k = Math.Max(0, Math.Min(tailCount, Math.Min(wanted.Count, order.Count)));
                n = k;
                offset = wanted.Count - k;
                designOffset = order.Count - k;
            }

            int matches = 0;
            var diffs = new List<string>();
            for (int i = 0; i < n; i++)
            {
                string want = order[designOffset + i];
                string got = actual(offset + i);
                if (string.Equals(want, got, StringComparison.Ordinal)) matches++;
                else if (diffs.Count < 12) diffs.Add($"{offset + i}:表{want}→实{got}");
            }

            Log($"逐位比对（{(wholePile ? "整堆" : "尾段")}）：{matches}/{n} 与设计表一致"
                + (diffs.Count > 0 ? "；不一致：" + string.Join(" ", diffs) : "（全部一致）"));

            int head = Math.Min(12, wanted.Count);
            var headList = new List<string>(head);
            for (int i = 0; i < head; i++) headList.Add(actual(i));
            Log($"实际抽牌堆前 {head} 张（先抽到的）：[{string.Join(",", headList)}]");

            int tail = Math.Min(9, wanted.Count);
            var tailList = new List<string>(tail);
            for (int i = wanted.Count - tail; i < wanted.Count; i++) tailList.Add(actual(i));
            Log($"实际抽牌堆后 {tail} 张（堆底）：[{string.Join(",", tailList)}]");
        }
        catch (Exception e)
        {
            Log("逐位比对日志失败（不影响排序）: " + e.Message);
        }
    }

    private static string SafeEntry(CardModel? card)
    {
        try { return card?.Id.Entry ?? "?"; } catch { return "?"; }
    }

    private static void Log(string message)
    {
        try { Logger.Log("[CharBoss] 牌堆：" + message); } catch { /* 忽略 */ }
    }

    // ═══════════════════════════════════════════════════════════════════════
    // 2026-12-03（用户第 4 条修正）：她的抽牌 / 弃牌要**正常触发**
    //   · 奇巧（`CardKeyword.Sly`：被丢弃时自动打出）
    //   · 绷带（`ToughBandages.AfterCardDiscarded`：每次弃牌获得格挡）
    //   · 速行者（`SpeedsterPower.AfterCardDrawn`：每抽一张对所有敌人 2 点伤害）
    //
    // 为什么不能只搬牌：上面三样全靠**钩子**。而影子玩家不在 `CombatState.Players` 里，
    // 原版 `CardPileCmd` 那条路对她是半残的（还可能建本地玩家的卡牌动画节点）⇒ 仍然用静默搬牌，
    // 但每搬一张就**照原版派发一次同样的钩子**（`Hook.AfterCardDrawn` / `Hook.AfterCardDiscarded`
    // + 她自己的遗物那几层，因为遗物钩子本来就不派发给影子玩家）+ 补一条战斗历史（`CardDrawnEntry`）。
    // ═══════════════════════════════════════════════════════════════════════

    /// <summary>按丢弃优先级挑出**最该丢**的那张（0 = 永不丢；平局按手牌顺序，确定性）。</summary>
    public static CardModel? WorstOf(PlayerCombatState pcs, Func<string, int> priority)
    {
        CardModel? worst = null;
        int worstPriority = int.MinValue;
        foreach (var card in pcs.Hand.Cards)
        {
            if (card == null) continue;
            string entry;
            try { entry = card.Id.Entry; } catch { continue; }
            int p = priority(entry);
            if (p <= 0) continue;
            if (p > worstPriority) { worstPriority = p; worst = card; }
        }
        return worst;
    }

    /// <summary>
    /// 她**真抽 N 张**（含奇巧/绷带/速行者要的那套钩子）。返回真的进了她手里的那些牌
    /// （给「拦掉原版抽牌后自己补」那条路用 —— 原版调用方要拿到抽到的牌继续算效果）。
    /// <paramref name="boss"/> 用来取「她的生物」与「她的遗物」；拿不到就只搬牌。
    /// </summary>
    public static List<CardModel> DrawWithHooks(Monsters.CharBossMonster? boss, PlayerCombatState pcs, int count,
                                                bool fromHandDraw, string why)
    {
        var drawn = new List<CardModel>();
        if (pcs == null) return drawn;
        for (int i = 0; i < count; i++)
        {
            if (pcs.DrawPile.IsEmpty) Reshuffle(pcs, boss);
            if (pcs.DrawPile.IsEmpty) return drawn;

            var card = pcs.DrawPile.Cards[0];
            pcs.DrawPile.RemoveInternal(card, true);
            pcs.Hand.AddInternal(card, -1, true);
            drawn.Add(card);
            FireDrawn(boss, card, fromHandDraw, why);
        }
        return drawn;
    }

    /// <summary>
    /// ★ v0.2.1243：**手里一张「可丢」的牌都没有**时 <see cref="DiscardOneByPriorityWithHooks"/>
    /// 返回的那个标记串。调用方认出它就应该**仍然把抽牌结算掉**（只抽不丢）。
    ///
    /// ★★★ v0.2.1244：这个标记的**处置改了**。v0.2.1243 是「整笔跳过（不丢也不抽）」，
    ///   实机证明那会让「本能反应」在手里全是 0 档时彻底停摆（用户报
    ///   「抽牌堆剩 3 张之后打攻击牌她怎么不抽牌/弃牌了」）⇒ 现在 `InstinctReactionPower.SettleOne`
    ///   认出它之后**照样抽 1 张**并打一行
    ///   `本能反应：这一手没有可丢的牌 ⇒ 只抽 1 张（手牌 N）`。
    ///   同时「手里全是 0 档」这件事本身也被机制改掉了（动态保护 + 逃脱计划当喂料）。
    ///   本方法仍然**只读**：返回标记时它不改任何状态（不改手牌、不改弃牌堆）。
    /// </summary>
    public const string NoDiscardableMarker = "（没有可丢的牌）";

    /// <summary>
    /// 按丢弃优先级丢一张（含奇巧自动打出 / 绷带 / 弃牌钩子）。
    /// 返回丢掉那张的 entry；**没有可丢的牌**时返回 <see cref="NoDiscardableMarker"/>（什么都不改）。
    /// </summary>
    public static string DiscardOneByPriorityWithHooks(Monsters.CharBossMonster? boss, PlayerCombatState pcs,
                                                      Func<string, int> priority, string why)
    {
        return DiscardOneByPriorityWithHooks(boss, pcs, priority, why, out _);
    }

    /// <summary>
    /// 同上，另外把**奇巧（Sly）那条自动出牌链**的 Task 交出来（v0.2.1632）。
    ///
    /// ★★★ 为什么要交出来：`FireDiscarded` 里那条 `CardCmd.AutoPlay(...)` 一直是
    /// **fire-and-forget**（`_ = autoPlay`），而它**不在 `ActionQueue` 里** ⇒ 它几时结算完
    /// 取决于本机的帧与动画，两端不一样。2026-12-25 21:56 那次联机不同步就是它：
    ///   同一个校验点上，房主那边「翻越撑击已经打出去、铁甲战士已死、牌进了她的弃牌堆」，
    ///   另一台还是「牌还在手上、人还活着」⇒ `After enemy turn end` 的校验和当场分叉。
    /// 现在由 `InstinctReactionPower.AfterCardPlayed`（**原版会 await 的钩子**）把这条链
    /// `await` 掉 ⇒ 两端都在「这张牌结算完」之前把自动出牌走完，次序完全一致。
    /// </summary>
    public static string DiscardOneByPriorityWithHooks(Monsters.CharBossMonster? boss, PlayerCombatState pcs,
                                                      Func<string, int> priority, string why,
                                                      out System.Threading.Tasks.Task slyChain)
    {
        slyChain = System.Threading.Tasks.Task.CompletedTask;
        try
        {
            var worst = WorstOf(pcs, priority);
            if (worst == null)
            {
                // ★ v0.2.1243：0 档（永不丢）变多以后这是正常工况，不是错误 ⇒ 只打一行日志就返回。
                if (_noDiscardLogs++ < 40)
                    Log($"没有可丢的牌（手里 {pcs.Hand.Cards.Count} 张全是优先级 0 / 不可丢）" +
                        $"⇒ 这一笔「{why}」整个跳过（不丢也不抽；不影响战斗）");
                return NoDiscardableMarker;
            }

            string name;
            try { name = worst.Id.Entry; } catch { name = "?"; }

            pcs.Hand.RemoveInternal(worst, true);
            pcs.DiscardPile.AddInternal(worst, -1, true);
            slyChain = FireDiscarded(boss, worst, why);
            return name;
        }
        catch (Exception e)
        {
            Log("按优先级丢牌失败（带钩子版）: " + e.Message);
            return "?";
        }
    }

    /// <summary>「没有可丢的牌」这条日志的限流计数（v0.2.1243）。</summary>
    private static int _noDiscardLogs;

    /// <summary>派发「她抽到一张牌」：战斗历史 + 钩子 + 她的遗物。</summary>
    private static void FireDrawn(Monsters.CharBossMonster? boss, CardModel card, bool fromHandDraw, string why)
    {
        try
        {
            var combat = boss?.CombatState;
            if (combat == null) return;

            // ① 战斗历史（谋杀按「她本场抽过几张」加伤、自动化、死亡行军都读它）
            try { MegaCrit.Sts2.Core.Combat.CombatManager.Instance.History.CardDrawn(combat, card, fromHandDraw); }
            catch (Exception e) { Log("补抽牌历史失败: " + e.Message); }

            // ② 原版钩子（速行者 `SpeedsterPower.AfterCardDrawn` 等就挂在这里）
            var ctx = new MegaCrit.Sts2.Core.GameActions.Multiplayer.BlockingPlayerChoiceContext();
            _ = MegaCrit.Sts2.Core.Hooks.Hook.AfterCardDrawn(combat, ctx, card, fromHandDraw)
                .ContinueWith(t => Log("AfterCardDrawn 派发异常: " + t.Exception?.GetBaseException().Message),
                              System.Threading.Tasks.TaskContinuationOptions.OnlyOnFaulted);

            // ③ 她自己的遗物（遗物钩子不派发给影子玩家，这里手动补齐）
            FireHerRelicHook(boss, m => m.AfterCardDrawn(ctx, card, fromHandDraw));

            // ④ ★ v0.2.1066（用户：「速行者有的时候不会触发（在触发她的特殊效果时）」）：
            //   速行者是**能力**（`SpeedsterPower`），上面那条 `Hook.AfterCardDrawn` 会调到它，
            //   但原版的条件是（反编译实证）：
            ///   `if (!fromHandDraw && card.Owner.Creature == Owner
            ///        && card.Owner.Creature.CombatState.CurrentSide == card.Owner.Creature.Side)`
            //   ⇒ 两条都可能让原版进不去：① 抽的是**回合起手**那种 `fromHandDraw = true` 的抽牌；
            //   ② 「本能反应」的抽牌发生在**玩家回合**（`CurrentSide == Player`、她在 Enemy 侧）。
            //   而用户看到的「有的时候不触发」正是第 ② 条：她自己回合里由牌抽的能触发，
            //   本能反应抽的一律不触发。
            //   与「绷带」同一个做法（见 `GrantBandagesBlock`）：**只在原版那条进不去时补跑一份**，
            //   不重复结算；`fromHandDraw` 那条也必须照抄 —— **回合起手的手牌刷新不给这份群伤**
            //   （v0.2.1069：用户实测「她的回合结束时怎么有 3×3 的伤害」，根因就是这里漏了 `!fromHandDraw`）。
            GrantSpeedsterDamage(boss, card, fromHandDraw, why);
        }
        catch (Exception e) { Log("派发抽牌钩子失败: " + e.Message); }
    }

    /// <summary>
    /// 速行者（`SpeedsterPower`）的**影子玩家补跑**：她每抽 1 张牌 ⇒ 对所有玩家造成 `层数` 点无来源伤害。
    ///
    /// 反编译 `SpeedsterPower.AfterCardDrawn`：
    /// <code>
    /// if (!fromHandDraw &amp;&amp; card.Owner.Creature == Owner
    ///     &amp;&amp; card.Owner.Creature.CombatState.CurrentSide == card.Owner.Creature.Side)
    ///     await CreatureCmd.Damage(ctx, CombatState.HittableEnemies, Amount, ValueProp.Unpowered, Owner);
    /// </code>
    /// ⇒ 原版只在「**非回合起手**的抽牌 + 她那一侧行动时」结算；「本能反应」在她的对手回合抽牌
    /// ⇒ 永远不结算。这里补上缺的那一半：条件与原版**互补**，不会双重结算。
    ///
    /// ★ v0.2.1069（用户：「为什么她的回合结束时会有 3×3 的伤害？你让她回合开始时的抽牌也触发速行者了？」）：
    ///   上一版漏抄了 `!fromHandDraw` ⇒ 她每回合**起手抽 3 张**（那 3 张是按 `fromHandDraw = true` 抽的）
    ///   也各打了 3 点，于是她回合结束时（= 玩家回合开始时刷新手牌的那一刻）冒出「3×3」。
    ///   现在照抄那一条：`fromHandDraw` 的抽牌**不给**这份群伤，只有真的「在回合中因为牌/触发而抽」的才算。
    ///
    /// ⚠ `HittableEnemies` 要**强制按「她出手」解析**（= 玩家侧全体）：本能反应发生在玩家回合，
    ///   默认语义会把「敌方」解析成她自己那一侧（同一坑见 `BossPotions.DrinkAsync`）。
    /// </summary>
    private static void GrantSpeedsterDamage(Monsters.CharBossMonster? boss, CardModel card,
                                            bool fromHandDraw, string why)
    {
        try
        {
            // ① 原版对「回合起手」这类抽牌**明确不结算**（`!fromHandDraw`）⇒ 跟着不算
            if (fromHandDraw) return;

            var creature = boss?.Creature;
            if (creature == null || !creature.IsAlive) return;

            var combat = creature.CombatState;
            if (combat == null) return;
            // ② 原版那条能跑 ⇒ 交给原版，绝不重复
            if (combat.CurrentSide == creature.Side) return;

            var power = creature.GetPower<MegaCrit.Sts2.Core.Models.Powers.SpeedsterPower>();
            if (power == null) return;

            int amount = 0;
            try { amount = (int)power.Amount; } catch { amount = 0; }
            if (amount <= 0) amount = 3;                    // 取不到层数时的兜底（速行者本体就是 3）

            // ★★ v0.2.1079（用户：「能不能从根上解决」）：**不再借用全局翻侧开关**。
            //   这条效果要打的是「所有真人玩家」，那就直接把玩家列表算出来传进去 ——
            //   既不需要翻 `HittableEnemies`、也不会因为谁忘了复位而污染玩家自己的牌
            //   （玩家 2026-12-03：「大限已至」把伤害算成了玩家自己的灾厄层数，正是全局开关被污染的样子）。
            var targets = new List<MegaCrit.Sts2.Core.Entities.Creatures.Creature>();
            try
            {
                foreach (var player in Core.BossLockOn.RealPlayers(combat))
                {
                    var c = player?.Creature;
                    if (c != null && c.IsAlive && !ReferenceEquals(c, creature)) targets.Add(c);
                }
            }
            catch { /* 取不到就走下面的兜底 */ }

            if (targets.Count == 0)
            {
                // 兜底：退回原版语义（这一条只在「拿不到真人玩家列表」时才会走到）
                try
                {
                    foreach (var c in combat.HittableEnemies)
                        if (c != null && c.IsAlive && !ReferenceEquals(c, creature)) targets.Add(c);
                }
                catch { /* 忽略 */ }
            }
            if (targets.Count == 0)
            {
                Log($"速行者：{SafeEntry(card)} 抽上来时找不到可命中的玩家 ⇒ 这份群伤这次不结算");
                return;
            }

            var ctx = new MegaCrit.Sts2.Core.GameActions.Multiplayer.BlockingPlayerChoiceContext();
            _ = MegaCrit.Sts2.Core.Commands.CreatureCmd.Damage(
                    ctx, targets, amount, MegaCrit.Sts2.Core.ValueProps.ValueProp.Unpowered, creature)
                .ContinueWith(t => Log("速行者群伤异常: " + t.Exception?.GetBaseException()),
                              System.Threading.Tasks.TaskContinuationOptions.OnlyOnFaulted);
            Log($"速行者：她抽到 {SafeEntry(card)} ⇒ 对 {targets.Count} 名玩家各 {amount} 点群伤" +
                $"（{why}；原版那条只在她自己回合、且非回合起手时结算，这里是影子玩家补跑）");
        }
        catch (Exception e) { Log("速行者补跑失败: " + e.Message); }
    }

    /// <summary>派发「她被丢掉一张牌」：钩子 + 她的遗物 + 奇巧自动打出。返回奇巧自动打出那条链（没触发就是已完成的 Task）。</summary>
    private static System.Threading.Tasks.Task FireDiscarded(Monsters.CharBossMonster? boss, CardModel card, string why)
    {
        System.Threading.Tasks.Task slyChain = System.Threading.Tasks.Task.CompletedTask;
        try
        {
            var combat = boss?.CombatState;
            var ctx = new MegaCrit.Sts2.Core.GameActions.Multiplayer.BlockingPlayerChoiceContext();

            // ① 原版钩子（弃牌类能力）
            if (combat != null)
            {
                _ = MegaCrit.Sts2.Core.Hooks.Hook.AfterCardDiscarded(combat, ctx, card)
                    .ContinueWith(t => Log("AfterCardDiscarded 派发异常: " + t.Exception?.GetBaseException().Message),
                                  System.Threading.Tasks.TaskContinuationOptions.OnlyOnFaulted);
            }

            // ② 她的遗物（绷带 `ToughBandages.AfterCardDiscarded` 就挂在这里）
            FireHerRelicHook(boss, m => m.AfterCardDiscarded(ctx, card));
            // ②′ ★★★ v0.2.1249（用户 2026-12-14：「**削弱华丽猎**：把**绷带换成斗篷扣**，
            //      **进阶 8 改为获得绷带而不是升级那几张卡牌**」）⇒ **这段保留不动，生效范围自己收了**。
            //    · 她的**基础**遗物表里已经把绷带换成斗篷扣（`GrandFinaleSilentScript.Relics()`）
            //      ⇒ **进阶 8 以下**她身上没有 `ToughBandages`，`GrantBandagesBlock` 里那段
            //      `is ToughBandages` 直接落空（一格挡都不给）—— **这正是要削掉的那份强度**。
            //    · **进阶 8 起**绷带由变体的 `AscensionRelics` 发回来
            //      （`BossDefs → SILENT_GRAND_FINALE.AscensionRelics`）⇒ 这段补跑**自动复活**，
            //      A8 那份奖励才是真的（不补的话：原版那条只认「她自己那一侧」，而她的弃牌几乎全在
            //      **玩家回合**里，绷带会变成一件什么都拿不到的空遗物）。
            //    · 斗篷扣的结算是**回合结束**那一笔，另有 `Core.CloakClaspPlays.RunAtTurnEnd`
            //      （由 `CharBossMonster.PlayPlannedCards` 在丢手牌之前调，按 `CLOAK_CLASP` 认遗物）
            //      ⇒ 两件遗物各走各的路，不会互相吞掉、也不会双份。
            //    （本方法下面那段 `GrantBandagesBlock` 的说明仍然有效：`Side == CurrentSide`
            //      在原版里把「玩家回合里的弃牌」挡掉了 ⇒ 只要她身上真有绷带就得补这一份。）
            GrantBandagesBlock(boss, card);

            // ③ 奇巧（`CardKeyword.Sly`）：被丢弃时**自动打出**
            if (IsSly(card))
            {
                // ⚠ 必须给**目标**并且 `skipCardPileVisuals: true`：影子玩家没有对应的卡牌节点，
                //   原版 AutoPlay 在搬牌/找 UI 那步会 NRE（v0.2.1064 实测：
                //   `奇巧自动打出异常: Object reference not set to an instance of an object`，
                //   于是「触不可及」被丢掉却没自动打出、也没拿到格挡）。
                MegaCrit.Sts2.Core.Entities.Creatures.Creature? target = null;
                try { target = BossPlanner.ChooseTarget(boss!, card); } catch { /* 无目标就传 null */ }
                var autoPlay = MegaCrit.Sts2.Core.Commands.CardCmd.AutoPlay(
                        ctx, card, target, MegaCrit.Sts2.Core.Entities.Cards.AutoPlayType.SlyDiscard,
                        skipXCapture: false, skipCardPileVisuals: true);
                _ = autoPlay.ContinueWith(t => Log("奇巧自动打出异常: " + t.Exception?.GetBaseException()),
                                          System.Threading.Tasks.TaskContinuationOptions.OnlyOnFaulted);
                // ★★★ v0.2.1257（用户：「玩家手速快就能用刚拿到的格挡挡住**连续反弹**后面几段 ⇒ 极易不同步」）：
                //   这条自动出牌链**不在 `ActionQueue` 里**（fire-and-forget），而原版多段攻击
                //   `AttackCommand.Execute` 是**每段之间 await 一次**（反编译 `AttackCommand.cs:971-1126`，
                //   含 `await Cmd.CustomScaledWait(...)`）⇒ 段间的缝隙里玩家的「防御」真的能插进来。
                //   现在：**多段的奇巧牌**（`Repeat > 1`，目前只有连续反弹 4/5 段）在整条链跑完之前
                //   把本机玩家的输入闸住（原版 `PlayerActionsDisabled`，见 `Core/SlyMultiHitGate`）。
                //   单段 / 群体 / 技能类奇巧牌（翻越撑击 / 铭记死亡 / 触不可及）`hits = 1` ⇒ 原样放行。
                SlyMultiHitGate.Begin(autoPlay, SafeEntry(card), SlyMultiHitGate.HitCountOf(card));
                Log($"奇巧：{SafeEntry(card)} 被丢弃 ⇒ 自动打出（{why}；目标={(target != null ? "有" : "无")}）");
                // ★ v0.2.1632：这条链交回给调用方 **await**（原来是 fire-and-forget ⇒ 两端结算时点不同 ⇒ 不同步）
                slyChain = autoPlay;
            }
        }
        catch (Exception e) { Log("派发弃牌钩子失败: " + e.Message); }
        return slyChain;
    }

    private static bool IsSly(CardModel card)
    {
        try
        {
            if (card.Keywords != null && card.Keywords.Contains(CardKeyword.Sly)) return true;
            return card.IsSlyThisTurn;
        }
        catch { return false; }
    }

    /// <summary>
    /// 绷带（`ToughBandages`）的影子玩家补跑：她弃一张牌就给格挡。
    ///
    /// 原版条件（反编译）：`card.Owner == Owner && Owner.Creature.Side == CurrentSide`
    /// ⇒ 只在「她自己那一侧行动时」给；而「本能反应」在**你的回合**里触发，条件不成立。
    /// 用户 2026-12-03 口径：「她每次弃牌都给格挡，但**她自己回合结束时的弃牌不算**」。
    /// 回合结束那条路走 `DiscardHand*`（不调 <see cref="FireDiscarded"/>）⇒ 天然不算。
    ///
    /// ★★★ v0.2.1249（用户 2026-12-14：「削弱华丽猎：**把绷带换成斗篷扣**，**进阶 8 改为获得
    ///   绷带**」）：这条补跑**还在，但生效范围自己收了** —— 它按「她身上真有 `ToughBandages`」判断，
    ///   而基础遗物表里绷带已换成斗篷扣 ⇒ **A8 以下这段落空（0 格挡）**，
    ///   **A8 起**绷带由变体 `AscensionRelics` 发回来 ⇒ 补跑自动复活。
    /// </summary>
    private static void GrantBandagesBlock(Monsters.CharBossMonster? boss, CardModel card)
    {
        try
        {
            var creature = boss?.Creature;
            if (creature == null || !creature.IsAlive) return;
            var relics = boss!.Shadow?.Relics;
            if (relics == null) return;

            for (int i = 0; i < relics.Count; i++)
            {
                if (relics[i] is not MegaCrit.Sts2.Core.Models.Relics.ToughBandages bandages) continue;

                decimal amount = 0m;
                try { amount = bandages.DynamicVars["Block"].BaseValue; } catch { amount = 0m; }
                if (amount <= 0m) amount = 3m;                  // 取不到数值时的兜底（塔1/塔2 都是 3）

                var ctx = new MegaCrit.Sts2.Core.GameActions.Multiplayer.BlockingPlayerChoiceContext();
                _ = MegaCrit.Sts2.Core.Commands.CreatureCmd.GainBlock(
                        creature, amount, MegaCrit.Sts2.Core.ValueProps.ValueProp.Unpowered, null)
                    .ContinueWith(t => Log("绷带给格挡异常: " + t.Exception?.GetBaseException()),
                                  System.Threading.Tasks.TaskContinuationOptions.OnlyOnFaulted);
                Log($"绷带：她弃掉 {SafeEntry(card)} ⇒ +{amount} 格挡" +
                    "（影子玩家补跑；她回合结束的弃牌不给，按用户口径）");
                return;
            }
        }
        catch (Exception e) { Log("绷带补跑失败: " + e.Message); }
    }

    /// <summary>把她每一个遗物模型的某个钩子跑一遍（没装那个遗物自然什么都不会发生）。</summary>
    private static void FireHerRelicHook(Monsters.CharBossMonster? boss,
        Action<MegaCrit.Sts2.Core.Models.AbstractModel> call)
    {
        try
        {
            var relics = boss?.Shadow?.Relics;
            if (relics == null) return;
            for (int i = 0; i < relics.Count; i++)
            {
                var relic = relics[i];
                if (relic is MegaCrit.Sts2.Core.Models.AbstractModel model)
                {
                    try { call(model); } catch { /* 单个遗物失败不影响其它 */ }
                }
            }
        }
        catch (Exception e) { Log("跑她遗物钩子失败: " + e.Message); }
    }
}
