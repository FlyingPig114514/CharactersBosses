#if STS2_111   // 观者 Boss 只在这个构建里
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.Powers;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Powers;
using CharacterBosses.Core;

namespace CharacterBosses.Powers;

/// <summary>
/// 二层 2 号观者 Boss「**保留观**」的特殊效果「**确立基础**」。
///
/// ★★★ v0.2.1297（用户 2026-12-15 改成现在这一版）：
/// > 确立基础：在你的回合结束时，你**随机一张**耗能小于 **3** 的被保留的牌在本场战斗中的耗能增加1。
/// > 每有一张卡牌的耗能被增加，观者就失去1点力量。
/// > 恐惧模式：在你的回合结束时，你**所有**耗能小于 3 的被保留的牌在本场战斗中的耗能增加1。
/// 同时用户点名：「**保留手牌** buff（代码上为不丢弃卡牌）**不再**会被她的特殊效果视为保留
/// 从而使导致耗能增加」⇒ `WillBeRetained` 里 v0.2.735 加的 `RetainHandPower` 那条判据**已删除**。
///
/// 与上一版（v0.2.735，2026-11-17）的差别：
///   · 阈值 **< 2 → < 3**（两个难度都改）；
///   · 普通模式从「所有 <2 的保留牌都 +1 费」改成「**随机一张**（<3）+1 费」；
///   · 恐惧模式从「所有保留牌（不限耗能）+1 费」改成「所有 **<3** 的保留牌 +1 费」；
///   · 普通模式仍是每张 +1 费就让观者 −1 力量（现在一回合只会 +1 张 ⇒ 一次 −1）；
///     恐惧模式照旧**不扣力量**（与上一版一致）。
///
/// ## 怎么知道「哪些牌被保留了」
///
/// · **主路** —— `AbstractModel.AfterFlush(choiceContext, player, flushedCards, retainedCards)`：
///   第 5 个参数 `retainedCards` 是 `FlushPlayerHand` 现算的 `cardsToRetain` ⇒ 权威名单。
/// · **兜底** —— `BeforeSideTurnEnd(Player 侧)`：那时手牌还没被弃，把「关键字保留 / 本回合保留」
///   的牌先算一遍（万一某个版本不给我们派发 `AfterFlush`，效果仍然在）。
/// 两条都会跑 ⇒ 用 `Settled`（按「玩家 + `PlayerCombatState.TurnNumber`」记账）**同一回合只结算一次**。
///
/// ⚠ 只对「被这只 Boss 锁定的那位玩家」生效（`BossLockOn.SpecialEffectAppliesTo`）——
///   多人时其余玩家不受影响（用户明确：单体特殊效果）。
/// ⚠ 「随机一张」**不许用 `Rng.Chaotic`**（本机随机、不联网 ⇒ 联机两端挑到不同的牌会当场分叉）：
///   只由同步状态算（玩家 NetId + `CombatState.RoundNumber` + 候选张数），与
///   `BossOmnisciencePower` 里同一套做法。
/// </summary>
public sealed class BossEstablishmentPower : PowerModel
{
    public override PowerType Type => PowerType.Buff;

    public override PowerStackType StackType => PowerStackType.Single;

    public override bool ShouldPlayVfx => false;

    private static int _logs;

    /// <summary>一张牌的耗能要**小于**这个数才会被加费（★ v0.2.1297：2 → 3，两个难度都用它）。</summary>
    private const int CostBelow = 3;

    /// <summary>「这位玩家这一回合结束已经结算过」—— 同一回合只结算一次（见类注释）。</summary>
    private sealed class TurnState
    {
        public int Turn;
        public bool Done;
        public readonly HashSet<CardModel> Cards = new();
    }

    private static readonly Dictionary<Player, TurnState> Settled = new();

    private static TurnState StateFor(Player player, int turn)
    {
        if (Settled.TryGetValue(player, out var state) && state.Turn == turn) return state;
        if (Settled.Count > 16) Settled.Clear();                    // 不该发生；防御性
        var fresh = new TurnState { Turn = turn };
        Settled[player] = fresh;
        return fresh;
    }

    private static int TurnOf(Player player)
    {
        try { return player.PlayerCombatState?.TurnNumber ?? 0; } catch { return 0; }
    }

    /// <summary>
    /// **主路**：手牌真正被「冲洗」完之后，`retainedCards` 就是这一回合结束被保留下来的全部卡牌。
    /// </summary>
    public override async Task AfterFlush(PlayerChoiceContext choiceContext, Player player,
                                          IReadOnlyCollection<CardModel> flushedCards,
                                          IReadOnlyCollection<CardModel> retainedCards)
    {
        try
        {
            if (player == null) return;
            if (!IsMine(player)) return;

            int count = 0;
            try { count = retainedCards?.Count ?? 0; } catch { /* 忽略 */ }

            // ★ v0.2.737（用户 2026-11-17：「金字塔和计划妥当**不丢弃**的牌费用也会上涨。
            //   **不丢弃不等于保留**」）：
            //   反编译 0.111 里这两样东西压根不是「保留」，而是**干脆不冲洗手牌**：
            //   `RunicPyramid.ShouldFlush(player) => false`、`WellLaidPlansPower.ShouldFlush(player) => false`
            //   ⇒ 手里所有牌都会作为「留下来的牌」出现在 `retainedCards` 里（并没有被标记成保留）。
            //   真正的「保留」只有两种：`CardKeyword.Retain` 关键字，和 `GiveSingleTurnRetain()`
            //   打上的单回合保留标记 —— 正好就是 `CardModel.ShouldRetainThisTurn` 的定义。
            //   ⇒ `AfterFlush` 这条主路也必须先按它过一遍，不能把整份 `retainedCards` 当成保留牌。
            var reallyRetained = new List<CardModel>();
            int keptButNotRetained = 0;
            foreach (var card in retainedCards ?? (IReadOnlyCollection<CardModel>)Array.Empty<CardModel>())
            {
                if (card == null) continue;
                if (WillBeRetained(card, player)) reallyRetained.Add(card);
                else keptButNotRetained++;
            }

            if (_logs++ < 24)
                Logger.Log($"[CharBoss] 确立基础：收到 AfterFlush —— {player.Character?.GetType().Name} 这一回合留在手牌 {count} 张，" +
                           $"其中**真正被保留** {reallyRetained.Count} 张" +
                           (keptButNotRetained > 0 ? $"（{keptButNotRetained} 张只是没被弃掉，例如金字塔/计划妥当 ⇒ 不算）" : string.Empty) +
                           $"（整理弃掉 {(flushedCards?.Count ?? 0)} 张）");

            await SettleAsync(choiceContext, player, reallyRetained, "AfterFlush");
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 确立基础：AfterFlush 结算失败（不影响战斗）: " + e.Message);
        }
    }

    /// <summary>
    /// **兜底路**：玩家回合结束（手牌还没弃）时，把手牌里「关键字保留 / 本回合保留」的牌先算一遍。
    /// 与 <see cref="AfterFlush"/> 靠 <see cref="Settled"/> 去重，谁先跑都不会重复结算。
    /// </summary>
    public override async Task BeforeSideTurnEnd(PlayerChoiceContext choiceContext, CombatSide side,
                                                 IEnumerable<Creature> participants)
    {
        if (side != CombatSide.Player) return;
        try
        {
            foreach (var creature in participants ?? (IEnumerable<Creature>)Array.Empty<Creature>())
            {
                try
                {
                    if (creature == null || !creature.IsAlive) continue;
                    var player = creature.Player;
                    if (player == null) continue;                          // 只处理真人玩家
                    if (!IsMine(player)) continue;                         // 单体：只对被锁定者

                    var hand = player.PlayerCombatState?.Hand?.Cards;
                    if (hand == null) continue;

                    var willRetain = new List<CardModel>();
                    foreach (var card in hand)
                    {
                        if (card == null) continue;
                        if (!WillBeRetained(card, player)) continue;
                        willRetain.Add(card);
                    }
                    await SettleAsync(choiceContext, player, willRetain, "BeforeSideTurnEnd");
                }
                catch (Exception e)
                {
                    Logger.Log("[CharBoss] 确立基础：处理某位玩家失败: " + e.Message);
                }
            }
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 确立基础结算失败（不影响战斗）: " + e.Message);
        }
    }

    /// <summary>
    /// 这张牌算不算「被保留」。
    ///
    /// ★★★ v0.2.1297（用户 2026-12-15：「****保留手牌** buff（代码上为不丢弃卡牌）不再会被她的特殊效果
    ///   视为保留从而使导致耗能增加**」）：v0.2.735 加的「她身上有 `RetainHandPower` ⇒ 整手都算保留」
    ///   **已删除**。现在只认**卡面自己的保留**：
    ///
    /// | 来源 | 引擎实现 | 算不算保留 |
    /// |---|---|---|
    /// | 自带「保留」关键字（时之沙 / 旋转打击 / 坚韧…） | `CardKeyword.Retain` | **算** |
    /// | 「保留手牌」buff（`RetainHandPower`，计数器 N 回合） | `ShouldFlush(player) =&gt; false` | **不算**（v0.2.1297 起） |
    /// | 金字塔（遗物 `RunicPyramid`） | `ShouldFlush(player) =&gt; false` | **不算** |
    /// | 计划妥当（`WellLaidPlansPower`） | `ShouldFlush(player) =&gt; false` | **不算** |
    /// | 别的「单回合保留」效果 | `GiveSingleTurnRetain()` ⇒ `CardModel.ShouldRetainThisTurn` | **算** |
    /// </summary>
    private static bool WillBeRetained(CardModel card, Player? player)
    {
        try
        {
            if (card.Keywords != null && card.Keywords.Contains(CardKeyword.Retain)) return true;
        }
        catch { /* 忽略 */ }
        try { if (card.ShouldRetainThisTurn) return true; } catch { /* 忽略 */ }
        return false;      // ★ v0.2.1297：不再把「保留手牌」buff / 金字塔 / 计划妥当 当成保留
    }

    private bool IsMine(Player? player)
    {
        try
        {
            var boss = Owner?.Monster as Monsters.CharBossMonster;
            if (boss == null || player == null) return false;
            return BossLockOn.SpecialEffectAppliesTo(boss, player);
        }
        catch { return false; }
    }

    /// <summary>
    /// 真正的结算。
    ///
    /// ★ v0.2.1297 口径：
    ///   · 候选 = 这一回合结束**被保留**（见 <see cref="WillBeRetained"/>）、**耗能 &lt; 3**、
    ///     而且**不是「没有耗能」的牌**（见 <see cref="IsCostless"/>）的卡；
    ///   · 普通版：**随机挑一张**加 1 费（本场战斗），然后观者 −1 力量；
    ///   · 恐惧版：**所有**候选都加 1 费，**不扣**她的力量；
    ///   · 同一回合只结算一次（`AfterFlush` 与 `BeforeSideTurnEnd` 谁先跑都算数，后来的直接退出）。
    /// </summary>
    private async Task SettleAsync(PlayerChoiceContext choiceContext, Player player,
                                   IEnumerable<CardModel>? retained, string source)
    {
        try
        {
            var boss = Owner?.Monster as Monsters.CharBossMonster;
            bool dread = Core.DreadMode.IsActive;
            int turn = TurnOf(player);
            var state = StateFor(player, turn);
            if (state.Done) return;                                    // ★ v0.2.1297：同一回合只结算一次

            // ① 先整理候选（顺序 = 传入顺序，两端一致）
            var candidates = new List<CardModel>();
            foreach (var card in retained ?? (IEnumerable<CardModel>)Array.Empty<CardModel>())
            {
                try
                {
                    if (card == null) continue;
                    if (state.Cards.Contains(card)) continue;
                    // ★ v0.2.736（用户 2026-11-17）：「有一些会保留的卡牌没有耗能（不能被打出，
                    //   例如悲伤和睡眠不佳）。保证它们留在手里不会让保留观减力量（因为它们没有耗能，
                    //   所以自然也增加不了）。X 牌判定上是 10 亿-1 费，应该没有这个问题。」
                    if (IsCostless(card)) continue;
                    int cost = 99;
                    try { cost = card.EnergyCost.GetWithModifiers(CostModifiers.All); } catch { cost = 99; }
                    if (cost >= CostBelow) continue;                   // ★ v0.2.1297：< 2 → < 3（两个难度）
                    candidates.Add(card);
                }
                catch (Exception e) { Logger.Log("[CharBoss] 确立基础：挑选候选失败: " + e.Message); }
            }
            if (candidates.Count == 0)
            {
                state.Done = true;
                return;
            }

            // ② 普通版只挑**一张**（确定性「随机」，见类注释），恐惧版全都要
            List<CardModel> picked;
            if (dread)
            {
                picked = candidates;
            }
            else
            {
                picked = new List<CardModel> { candidates[PickIndex(player, candidates.Count)] };
            }

            int bumped = 0;
            foreach (var card in picked)
            {
                try
                {
                    card.EnergyCost.AddThisCombat(1, false);
                    state.Cards.Add(card);
                    bumped++;
                    if (_logs++ < 24)
                        Logger.Log($"[CharBoss] 确立基础（{(dread ? "恐惧版" : "普通版")}·{source}）" +
                                   $"（候选 {candidates.Count} 张）：{player.Character?.GetType().Name} 被保留的 " +
                                   $"{SafeEntry(card)} 耗能 +1（本场战斗）" +
                                   (dread ? "（恐惧版不扣她的力量）" : string.Empty));
                }
                catch (Exception e) { Logger.Log("[CharBoss] 确立基础：加费失败: " + e.Message); }
            }
            state.Done = true;

            // ③ 普通版：每有一张牌的耗能被增加 ⇒ 她失去 **1** 点力量（恐惧版不扣）
            //    ★ v0.2.1297 起普通版一回合只会 +1 张 ⇒ 一次只 −1。
            if (!dread && bumped > 0 && boss?.Creature != null && boss.Creature.IsAlive)
            {
                try
                {
                    int loss = bumped;
                    await PowerCmd.Apply<StrengthPower>(choiceContext, boss.Creature, -loss, boss.Creature, null, false);
                    Logger.Log($"[CharBoss] 确立基础：这次给 {bumped} 张保留牌加费 ⇒ 观者失去 {loss} 点力量");
                }
                catch (Exception e) { Logger.Log("[CharBoss] 确立基础：扣力量失败: " + e.Message); }
            }
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 确立基础：结算异常（不影响战斗）: " + e.Message);
        }
    }

    /// <summary>
    /// 普通版「随机一张」的下标 —— ★ **绝不用 `Rng.Chaotic`**（本机随机、不联网 ⇒ 联机两端挑到
    /// 不同的牌，一端 +1 费另一端没有 ⇒ 当场分叉）。只由**同步状态**算：玩家 NetId +
    /// `CombatState.RoundNumber` + 候选张数；与 `BossOmnisciencePower` 里同一套写法。
    /// </summary>
    private static int PickIndex(Player player, int count)
    {
        int divisor = Math.Max(1, count);
        int seedMix;
        try { seedMix = (int)(player.NetId % 100000UL); } catch { seedMix = 0; }
        int roundNo;
        try { roundNo = Math.Max(1, player.Creature?.CombatState?.RoundNumber ?? 1); } catch { roundNo = 1; }
        int index = (((seedMix % divisor) + (roundNo * 31) % divisor + (count * 17) % divisor) % divisor + divisor) % divisor;
        return Math.Max(0, Math.Min(index, count - 1));
    }

    /// <summary>
    /// 这张牌**压根没有耗能**吗（打不出的状态牌 / 诅咒，例如「悲伤」「睡眠不佳」，以及 X 费牌）。
    ///
    /// 用户 2026-11-17：「有一些会保留的卡牌没有耗能（不能被打出，例如悲伤和睡眠不佳）。
    /// 保证它们留在手里不会让保留观减力量（因为他们没有耗能，所以自然也增加不了）。
    /// X 牌我记得判定上是 10 亿-1 费，应该没有这个问题。」
    /// ⇒ 三条任意命中就跳过：① `Unplayable` 关键字；② `CostsX`（X 费，涨 1 点毫无意义）；
    ///   ③ 解析出来的耗能是**负数**（引擎里「无耗能」用的就是负值哨兵，这种牌 `&lt; 2` 也成立，
    ///   所以必须单独排掉，否则会白送她一个 −2 力量）。
    /// </summary>
    private static bool IsCostless(CardModel card)
    {
        try
        {
            if (card.Keywords != null && card.Keywords.Contains(CardKeyword.Unplayable)) return true;
        }
        catch { /* 忽略 */ }
        try { if (card.EnergyCost.CostsX) return true; } catch { /* 忽略 */ }
        try { if (card.EnergyCost.GetWithModifiers(CostModifiers.All) < 0) return true; } catch { /* 忽略 */ }
        return false;
    }

    private static string SafeEntry(CardModel? card)
    {
        try { return card?.Id.Entry ?? "?"; } catch { return "?"; }
    }
}
#endif
