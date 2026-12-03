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
        "MURDER",          // 谋杀（全难度都是升级版，见 GrandFinaleSilentScript.PrepareCard）
        "SUCKER_PUNCH",    // 突然一拳：伤害 + 虚弱
        "LEG_SWEEP",       // 扫腿：虚弱 + 大量格挡
        "DAGGER_THROW",    // 投掷匕首：伤害 + 抽 1
        "RICOCHET",        // 连续反弹
        "FLICK_FLACK",     // 翻越撑击：群攻
        "UNTOUCHABLE",     // 触不可及：大格挡
        "SURVIVOR",        // 生存者：格挡 + 弃 1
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
            case "BACKFLIP": return 2;
            case "ESCAPE_PLAN": return 1;
            case "PREPARED": return 1;
            case "DAGGER_THROW": return 1;
            default: return 0;
        }
    }

    /// <summary>
    /// **抽牌牌**的常规出牌顺序（用户 2026-12-03：「抽上来的逃脱计划为什么不出？」）。
    /// 它们平时照常打 —— 只有「凑华丽」判定要留着（抽牌堆快见底 + 手里有华丽收场）时才整组跳过。
    /// 排序：抽得多的先（杂技 3 → 后空翻 2），0 费的紧跟（逃脱计划 / 早有准备）。
    /// </summary>
    private static readonly string[] DrawCardOrder =
    {
        "ACROBATICS",   // 杂技：1 费抽 3 弃 1
        "BACKFLIP",     // 后空翻：1 费 5 格挡 + 抽 2
        "ESCAPE_PLAN",  // 逃脱计划：0 费抽 1（抽到技能牌再给 3 格挡）
        "PREPARED",     // 早有准备：0 费抽 1 弃 1
    };

    /// <summary>
    /// 算这一回合的计划。
    /// <paramref name="pcs"/> 是她的影子玩家状态（手牌/抽牌堆/弃牌堆/能量都是真的）。
    /// </summary>
    public static List<PlannedPlay> Plan(CharBossMonster boss, PlayerCombatState pcs, BossDefinition def)
    {
        var result = new List<PlannedPlay>();
        int energy = Math.Max(0, pcs.Energy);
        int drawLeft = pcs.DrawPile.Cards.Count;
        var hand = pcs.Hand.Cards.Where(c => c != null).ToList();
        var used = new HashSet<CardModel>();

        // 每次规划都从零重算「虚意图」（`Finish` 里重填）；放在这里先清一次，
        // 万一这次规划提前抛异常，面板上也不会挂着上一手的旧虚意图。
        try { boss.HollowPlays.Clear(); } catch { /* 纯显示 */ }

        Logger.Log($"[CharBoss] 华丽猎 AI：回合 {boss.TurnNumber} 手牌 {hand.Count} 张 " +
                   $"[{string.Join(",", hand.Select(Entry))}] 能量 {energy} 抽牌堆 {drawLeft} 弃牌堆 {pcs.DiscardPile.Cards.Count}");

        // ── ① 第 1 回合：速行者+ → 背刺（用户点名「第一回合必出」） ──
        if (boss.TurnNumber <= 1)
        {
            foreach (var entry in new[] { "SPEEDSTER", "BACKSTAB" })
            {
                var card = FindInHand(hand, entry);
                if (card == null) continue;
                if (!TryAdd(boss, card, ref energy, result, used, "第 1 回合固定出牌")) continue;
            }
        }

        // ── 华丽收场：保留关键字（没打出去就留在手里） ──
        var finale = FindInHand(hand, GrandFinale);
        if (finale != null) EnsureRetain(finale);

        int finaleCost = finale == null ? 0 : BossPlanner.CostOf(finale);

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

        // ── ③ 凑华丽：**只在「抽牌堆快见底」时才限制抽牌牌** ──
        //
        // 用户 2026-12-03：「最后几张牌时，她会尽量凑出能打华丽的方法（选择出或者不出杂技早有准备和后空翻）」
        // ⇒ 抽牌牌平时**照常打**（尤其 0 费的逃脱计划 / 早有准备，不打反而是浪费）；
        //   只有「手里有华丽收场 + 抽牌堆已经不多」时才进入「打不打这几张」的判断：
        //   算得出「打完就见底、还剩能量打华丽收场」⇒ 打；算不出来 ⇒ 这几张本回合**一张都不打**。
        //
        // 这一段整体排在 ④ 价值序**之前** ⇒ 只要能凑出华丽收场，**谋杀等牌一张都不会先被打掉**
        // （用户口径：「可以为了凑华丽让华丽打出而不出谋杀」）；凑出来之后剩下的能量照常花（见下面的不早返回）。
        const int NearEnd = 8;
        bool holdDraws = false;
        if (!finalePlayed && finale != null && drawLeft > 0 && !used.Contains(finale) && drawLeft <= NearEnd)
        {
            holdDraws = !TryPlanGrandFinaleDraws(boss, pcs, hand, finale, finaleCost,
                                                ref energy, ref drawLeft, result, used);
            // 抽牌牌把她自己能抽到的那些算进去之后，抽牌堆可能已经见底 ⇒ 当场打华丽收场
            if (!holdDraws && drawLeft <= 0 && finaleCost <= energy && !used.Contains(finale))
            {
                if (TryAdd(boss, finale, ref energy, result, used, "凑华丽成功 ⇒ 华丽收场"))
                {
                    finalePlayed = true;
                    // ★ v0.2.1068：同样**不早返回** —— 华丽收场是 0 费，剩下的能量还要留给谋杀/格挡。
                }
            }
        }

        // ── ④ 剩下的能量按价值序贪心（非抽牌牌） ──
        foreach (var entry in PlayOrder)
        {
            var card = FindInHand(hand, entry);
            if (card == null || used.Contains(card)) continue;
            if (!TryAdd(boss, card, ref energy, result, used, "价值序")) continue;
        }

        // ── ④′ 抽牌牌：**平时照常打**（0 费的先打），只有「凑华丽」判定要留着时才跳过 ──
        //   ★ v0.2.1068：华丽收场**已经打出去**时也不打抽牌牌 —— 她的抽牌堆刚被抽空，
        //  这时候抽只会在弃牌堆里翻，白花能量（剩下的能量交给 ④″ 补格挡/输出）。
        if (!holdDraws && !finalePlayed)
        {
            foreach (var entry in DrawCardOrder)
            {
                var card = FindInHand(hand, entry);
                if (card == null || used.Contains(card)) continue;
                if (!TryAdd(boss, card, ref energy, result, used, "抽牌牌")) continue;
            }
        }

        // ── ④″ 还有能量时，手里剩下的牌按「费用低→高」补完（避免留下能量不用） ──
        foreach (var card in hand.OrderBy(BossPlanner.CostOf).ThenBy(Entry, StringComparer.Ordinal))
        {
            if (used.Contains(card)) continue;
            if (Entry(card) == GrandFinale) continue;         // 华丽收场只经 ②/③ 打
            if (DrawsOf(Entry(card)) > 0) continue;           // 抽牌牌已在 ④′ 处理
            if (!TryAdd(boss, card, ref energy, result, used, "补完剩余能量")) continue;
        }

        return Finish(boss, result);
    }

    /// <summary>
    /// 「凑华丽」：把手里能抽牌的牌**按子集**试一遍 —— 只有当「打完之后抽牌堆见底
    /// **且**还留着打华丽收场的能量」时才真的打；凑不出来就一张都不打（用户口径：
    /// 「选择出或者不出杂技 / 早有准备 / 后空翻」）。
    ///
    /// ★ v0.2.1066（用户：「可以打出华丽的窗口有点儿少，按理说那三张抽牌卡
    ///   （早有准备抽1、后空翻抽2、杂技抽3）在不同排列组合下可以覆盖 1～6 抽，
    ///   也就是说华丽应该在六种情况下都可以被打出，但实际上只有三种」）：
    ///   原来这里是**贪心**（按「抽得多 → 便宜」一张张往下拿），只要第一张选得不对
    ///   （例如抽牌堆只剩 4 张却先拿了抽 3 的杂技、再拿抽 2 的后空翻 ⇒ 花 2 费）
    ///   就算不出「杂技 + 早有准备 = 4 抽只花 1 费」这种更省的组合 ⇒ 一半的窗口白丢。
    ///   现在改成**子集搜索**（手牌里能抽牌的牌最多 4~5 张 ⇒ 最多 32 个组合，开销可忽略）：
    ///     ① 抽到的总数 ≥ 抽牌堆剩余张数（能把堆抽空 = 华丽收场可打）；
    ///     ② 这组牌的费用 + 华丽收场的费用 ≤ 当前能量；
    ///     ③ 在满足前两条的组合里挑 **最省能量 → 张数最少 → 抽得刚好（不过抽）** 的那一组。
    ///
    /// 返回 <c>true</c> = 凑得出来、抽牌牌已经进了计划（此时本回合不再按常规打抽牌牌）；
    /// 返回 <c>false</c> = 凑不出来 ⇒ 调用方本回合**不打任何抽牌牌**（留着）。
    /// </summary>
    private static bool TryPlanGrandFinaleDraws(CharBossMonster boss, PlayerCombatState pcs,
        List<CardModel> hand, CardModel finale, int finaleCost,
        ref int energy, ref int drawLeft, List<PlannedPlay> result, HashSet<CardModel> used)
    {
        // 可用的抽牌牌（手牌顺序，保证确定性）
        var drawers = hand
            .Where(c => c != null && !used.Contains(c) && DrawsOf(Entry(c)) > 0)
            .ToList();
        if (drawers.Count == 0) return false;

        int bestMask = 0, bestCost = int.MaxValue, bestCount = int.MaxValue, bestDraws = int.MaxValue;

        for (int mask = 1; mask < (1 << drawers.Count); mask++)
        {
            int cost = 0, draws = 0, count = 0;
            for (int i = 0; i < drawers.Count; i++)
            {
                if ((mask & (1 << i)) == 0) continue;
                cost += BossPlanner.CostOf(drawers[i]);
                draws += DrawsOf(Entry(drawers[i]));
                count++;
            }
            if (draws < drawLeft) continue;                   // 抽不空 ⇒ 华丽收场打不出来
            if (cost > energy) continue;                       // 这几张都打不起
            if (finaleCost > energy - cost) continue;          // 抽完就没费打华丽收场了

            bool better = cost < bestCost
                       || (cost == bestCost && count < bestCount)
                       || (cost == bestCost && count == bestCount && draws < bestDraws);
            if (!better) continue;
            bestMask = mask; bestCost = cost; bestCount = count; bestDraws = draws;
        }

        if (bestMask == 0)
        {
            Logger.Log($"[CharBoss] 华丽猎 AI：凑华丽**凑不出来**（抽牌堆 {drawLeft} 张、能量 {energy}、" +
                       $"华丽收场要 {finaleCost}；手里的抽牌牌 " +
                       $"[{string.Join(",", drawers.Select(c => $"{Entry(c)}:{DrawsOf(Entry(c))}抽{BossPlanner.CostOf(c)}费"))}]" +
                       $"）⇒ 本回合杂技/早有准备/后空翻/逃脱计划一律不打，留着");
            return false;
        }

        // 按「抽得多 → 便宜」的观感顺序真的出牌（同组内顺序不影响结果，只为了让日志好读）
        var picked = new List<CardModel>();
        for (int i = 0; i < drawers.Count; i++)
            if ((bestMask & (1 << i)) != 0) picked.Add(drawers[i]);
        picked = picked
            .OrderByDescending(c => DrawsOf(Entry(c)))
            .ThenBy(BossPlanner.CostOf)
            .ToList();

        Logger.Log($"[CharBoss] 华丽猎 AI：凑华丽 ⇒ 选这 {picked.Count} 张 " +
                   $"[{string.Join(",", picked.Select(c => Entry(c)))}]（共 {bestDraws} 抽 / {bestCost} 费，" +
                   $"抽牌堆 {drawLeft} 张 ⇒ 见底后还剩 {energy - bestCost} 费打华丽收场，要 {finaleCost}）");

        foreach (var card in picked)
        {
            int cost = BossPlanner.CostOf(card);
            if (!TryAdd(boss, card, ref energy, result, used, "凑华丽：先抽牌")) continue;
            drawLeft = Math.Max(0, drawLeft - DrawsOf(Entry(card)));
            Logger.Log($"[CharBoss] 华丽猎 AI：凑华丽 ⇒ 打 {Entry(card)}（抽 {DrawsOf(Entry(card))} 张，花费 {cost}）" +
                       $"⇒ 抽牌堆剩 {drawLeft}、能量 {energy}");
        }
        return true;
    }

    /// <summary>把一张牌加进计划（顺手扣能量、记攻击目标与意图）。打不起 / 没目标就返回 false。</summary>
    private static bool TryAdd(CharBossMonster boss, CardModel card, ref int energy,
        List<PlannedPlay> result, HashSet<CardModel> used, string why)
    {
        try
        {
            int cost = BossPlanner.CostOf(card);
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
            return true;
        }
        catch (Exception e)
        {
            Logger.Log($"[CharBoss] 华丽猎：{Entry(card)} 的虚意图算不出来: " + e.Message);
            return false;
        }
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

    /// <summary>给华丽收场打上「保留」（没打出去就留在手里）。幂等。</summary>
    private static void EnsureRetain(CardModel card)
    {
        try
        {
            if (card.Keywords != null && card.Keywords.Contains(CardKeyword.Retain)) return;
            MegaCrit.Sts2.Core.Commands.CardCmd.ApplyKeyword(card, CardKeyword.Retain);
            Logger.Log("[CharBoss] 华丽猎：给「华丽收场」打上「保留」（没打出去就留在手里）");
        }
        catch (Exception e) { Logger.Log("[CharBoss] 华丽猎：加「保留」失败: " + e.Message); }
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

    private static string Name(MegaCrit.Sts2.Core.Entities.Creatures.Creature? c)
    {
        try { return c?.Name ?? "?"; } catch { return "?"; }
    }
}
