using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Powers;
using MegaCrit.Sts2.Core.MonsterMoves.Intents;
using CharacterBosses.Monsters;

namespace CharacterBosses.Core;

/// <summary>
/// 二层「**杂耍战**」的新版特殊效果「**燃烧契约**」（用户 2026-12-22）：
///
/// > 战斗开始时，你获得 1 层杂耍。铁甲战士通过杂耍生成的牌带有「虚无」和「消耗」。
/// > 每当你通过杂耍复制攻击牌时，也将其的 1 张复制品加入铁甲战士的手牌，且其本回合免费。
/// > （恐惧：战斗开始时你获得 **2** 层杂耍。）
///
/// 用户附注（逐字）：
/// > 「杂耍只给被锁定玩家，战士也只会获得被锁定玩家的杂耍的牌。因为这些牌也是杂耍生成的，
/// >   所以也具有虚无和消耗。这些牌会在通过惊逃打出的牌之前打出。因为是免费，所以一定能打出。
/// >   要保证复制品完全一致，并且伤害预览正确。恐惧模式看似是增强玩家，但这会导致玩家每用杂耍
/// >   复制一次就会给他发两张攻击牌，极大的增加玩家的防御压力」
///
/// 实现三块：
///   ① **战斗开始时给被锁定玩家 `JugglingPower`**（1 层 / 恐惧 2 层）——<see cref="GiveJugglingAsync"/>，
///      由 `Powers/BossBurningPactPower.AfterApplied` 调。
///   ② **玩家那边的杂耍真复制了牌时**（原版 `JugglingPower.AfterCardPlayed` 只在「每回合第 3 张攻击牌」
///      那一刻复制 `Amount` 张）⇒ 我们**照着同一时机**给铁甲战士也发 `Amount` 张同款复制品
///      （`CreateClone()` = **完全一致**；再加「虚无 + 消耗」；放进她的影子玩家手牌）。
///      见 <see cref="NotePlayerCardPlayed"/> / <see cref="JugglingCopyFollowPatch"/>。
///   ③ **她的回合**把这些复制品**追加进 `Plan` 的末尾** ⇒ 顺序天然是「剧本牌 → 复制品 → 惊逃」，
///      而意图 / 手牌栏 / 伤害预览全都走 `Plan` 同一条路（<see cref="AppendPlannedPlays"/>）。
/// </summary>
internal static class JugglingCopies
{
    /// <summary>杂耍战的设计 Key。</summary>
    internal const string JugglerKey = "IRONCLAD_JUGGLER";

    /// <summary>她手里那些「玩家杂耍复制过来的牌」（引用相等）。</summary>
    private static readonly List<CardModel> _copies = new();

    private static void Log(string message)
    {
        try { Logger.Log("[CharBoss] 杂耍复制：" + message); } catch { /* 忽略 */ }
    }

    internal static bool IsCopy(CardModel? card)
    {
        if (card == null) return false;
        for (int i = 0; i < _copies.Count; i++)
            if (ReferenceEquals(_copies[i], card)) return true;
        return false;
    }

    internal static bool IsJuggler(CharBossMonster? boss)
    {
        try
        {
            if (boss == null) return false;
            if (string.Equals(boss.SpawnVariantKey, JugglerKey, StringComparison.Ordinal)) return true;
            if (string.Equals(boss.PinnedVariantKey, JugglerKey, StringComparison.Ordinal)) return true;
            // 兜底：这套设计的特殊效果就是「燃烧契约」
            return boss.Def?.SpecialPowerForAct(boss.ActIndex) == typeof(Powers.BossBurningPactPower);
        }
        catch { return false; }
    }

    private static CharBossMonster? FindJuggler(MegaCrit.Sts2.Core.Combat.ICombatState? combat)
    {
        try
        {
            if (combat == null) return null;
            foreach (var c in combat.Enemies)
            {
                if (c?.Monster is CharBossMonster b && IsJuggler(b)) return b;
            }
        }
        catch { /* 忽略 */ }
        return null;
    }

    // ── ① 战斗开始时给被锁定玩家杂耍 ────────────────────────────────────────

    internal static async Task GiveJugglingAsync(CharBossMonster? boss)
    {
        try
        {
            if (boss?.Creature == null) return;
            var target = BossLockOn.TargetFor(boss);
            if (target?.Creature == null)
            {
                Log("拿不到被锁定的玩家 ⇒ 本次不发「杂耍」");
                return;
            }
            int stacks = DreadMode.IsActive ? 2 : 1;
            var ctx = new ThrowingPlayerChoiceContext();
            await PowerCmd.Apply<JugglingPower>(ctx, target.Creature, stacks, boss.Creature, null, false);
            Log($"战斗开始：给被锁定的玩家 {target.Creature?.Name ?? "?"} 挂上 {stacks} 层「杂耍」" +
                $"（恐惧={DreadMode.IsActive}）");
        }
        catch (Exception e) { Log("发「杂耍」失败: " + e.Message); }
    }

    // ── ② 玩家那边的杂耍复制了牌 ⇒ 也给铁甲战士一张 ────────────────────────

    /// <summary>`Hook.AfterCardPlayed` 里调（同步入口，克隆与入牌堆走 fire-and-forget）。</summary>
    internal static void NotePlayerCardPlayed(CardPlay? cardPlay)
    {
        try
        {
            var card = cardPlay?.Card;
            var player = cardPlay?.Player;
            if (card == null || player?.Creature == null) return;
            if (card.Type != CardType.Attack) return;
            if (player.Creature.Monster != null) return;         // 她 / 随从打的牌不算

            var jp = player.Creature.GetPower<JugglingPower>();
            if (jp == null) return;                              // 这位玩家身上没有杂耍

            var combat = player.Creature.CombatState;
            var boss = FindJuggler(combat);
            if (boss == null) return;

            // 原版 `JugglingPower` 只在「每回合第 3 张攻击牌」那一刻复制（BeforeCardPlayed 里的计数）
            int attacks;
            try
            {
                attacks = CombatManager.Instance.History.CardPlaysStarted.Count(
                    e => e.CardPlay != null
                         && e.CardPlay.Card != null
                         && e.CardPlay.Card.Type == CardType.Attack
                         && e.CardPlay.Player == player
                         && e.HappenedThisTurn(combat!));
            }
            catch { attacks = 3; }                               // 读不到历史就按「正好是第 3 张」处理
            if (attacks != 3) return;

            // 「战士也只会获得被锁定玩家的杂耍的牌」
            if (BossLockOn.TargetFor(boss) != player) return;

            int count = Math.Max(1, (int)jp.Amount);
            Fire(CloneForBossAsync(boss, card, count));
        }
        catch (Exception e) { Log("判定失败: " + e.Message); }
    }

    private static async Task CloneForBossAsync(CharBossMonster boss, CardModel source, int count)
    {
        try
        {
            var shadow = boss.Shadow;
            if (shadow == null) { Log("没有影子玩家 ⇒ 不发复制品"); return; }
            int made = 0;
            for (int i = 0; i < count; i++)
            {
                var clone = source.CreateClone();
                if (clone == null) continue;
                // 「这些牌也是杂耍生成的，所以也具有虚无和消耗」
                try { CardCmd.ApplyKeyword(clone, CardKeyword.Ethereal); } catch { /* 忽略 */ }
                try { CardCmd.ApplyKeyword(clone, CardKeyword.Exhaust); } catch { /* 忽略 */ }
                try { clone.SetToFreeThisTurn(); } catch { /* 忽略 */ }
                await CardPileCmd.AddGeneratedCardToCombat(clone, PileType.Hand, shadow);
                _copies.Add(clone);
                // ★★ v0.2.1552：**当场**把它追加进她这一回合的计划（她的 `Plan` 在玩家回合开始时就排好了 ⇒
                //   只在 `PrepareTurn` 里追加会来不及，用户 2026-12-22 实测：「看着没成功让他获得复制品」
                //   —— 牌是进了她的手，但计划里没有 ⇒ 手牌栏不显示、也不会被打出）。
                AppendToPlanNow(boss, clone);
                made++;
            }
            if (made > 0)
                Log($"[v2] 玩家杂耍复制了 {source.Id?.Entry} ⇒ 也给铁甲战士 {made} 张" +
                    $"（完全一致 + 虚无 + 消耗 + 本回合免费）");
        }
        catch (Exception e) { Log("发复制品失败: " + e.Message); }
    }

    /// <summary>
    /// 复制品一到手就**立刻**进她这一回合的计划（+ 重排意图 + 刷新手牌栏）。
    /// 她的 `Plan` 是在**玩家回合开始**时排好的，所以「只在 PrepareTurn 里追加」永远来不及。
    /// </summary>
    private static void AppendToPlanNow(CharBossMonster boss, CardModel clone)
    {
        try
        {
            var pcs = boss.Shadow?.PlayerCombatState;
            var hand = pcs?.Hand?.Cards;
            if (hand == null) { Log("[v2] 追加计划：拿不到她的手牌（pcs/hand=null）⇒ 没加"); return; }
            bool inHand = false;
            int handCount = 0;
            foreach (var c in hand)
            {
                handCount++;
                if (ReferenceEquals(c, clone)) { inHand = true; break; }
            }
            if (!inHand)
            {
                Log($"[v2] 追加计划：这张克隆**不在她手牌里**（手牌 {handCount} 张）⇒ 没加");
                return;
            }

            Creature? target = null;
            try { target = BossLockOn.TargetFor(boss)?.Creature; } catch { target = null; }
            if (target == null) { try { target = boss.Creature; } catch { target = null; } }
            if (target == null) { Log("[v2] 追加计划：拿不到目标生物 ⇒ 没加"); return; }

            List<AbstractIntent> intents = new();
            try { intents = BossIntentBuilder.IntentsFor(clone, target); }
            catch { /* 算不出意图也照样进计划 */ }

            // 已经在计划里就别重复加
            foreach (var p in boss.Plan)
            {
                if (p != null && ReferenceEquals(p.Card, clone))
                {
                    Log("[v2] 追加计划：这张克隆已经在计划里了 ⇒ 不重复加");
                    return;
                }
            }
            boss.Plan.Add(new PlannedPlay
            {
                Card = clone,
                Target = target,
                Cost = 0,
                StarCost = 0,
                Intents = intents ?? new List<AbstractIntent>(),
            });
            try { boss.RefreshPlannedIntents(); } catch { /* 下一帧兜底 */ }
            try { CharacterBosses.UI.BossHandUi.RefreshForce(boss); } catch { /* 纯显示 */ }
            Log($"[v2] 已把 {clone.Id?.Entry} 追加进本回合计划（排在剧本牌之后、惊逃之前；当前计划 {boss.Plan.Count} 张）");
        }
        catch (Exception e) { Log("[v2] 立刻追加计划失败: " + e.Message); }
    }

    // ── ③ 她回合开始：把复制品追加进 Plan 末尾 ─────────────────────────────

    /// <summary>
    /// 在 `CharBossMonster.PrepareTurn` 排完剧本计划之后调。
    /// 追加到**末尾** ⇒ 「剧本那几张 → 玩家杂耍复制品 → 惊逃」这个顺序；
    /// 而且意图 / 手牌栏 / 伤害预览全都读 `Plan`，所以「伤害预览正确」这条自动成立。
    /// </summary>
    internal static void AppendPlannedPlays(CharBossMonster? boss, PlayerCombatState? pcs, List<PlannedPlay>? plan)
    {
        try
        {
            if (boss == null || pcs == null || plan == null) return;
            if (!IsJuggler(boss)) return;
            var hand = pcs.Hand?.Cards;
            if (hand == null) { _copies.Clear(); return; }

            Creature? target = null;
            try { target = BossLockOn.TargetFor(boss)?.Creature; } catch { target = null; }
            if (target == null) { try { target = boss.Creature; } catch { target = null; } }

            int added = 0;
            for (int i = _copies.Count - 1; i >= 0; i--)
            {
                var copy = _copies[i];
                if (copy == null) { _copies.RemoveAt(i); continue; }
                bool inHand = false;
                foreach (var c in hand)
                {
                    if (ReferenceEquals(c, copy)) { inHand = true; break; }
                }
                if (!inHand) { _copies.RemoveAt(i); continue; }   // 已经打完 / 被烧掉 ⇒ 清掉记录

                List<AbstractIntent> intents = new();
                try { intents = BossIntentBuilder.IntentsFor(copy, target); }
                catch { /* 算不出意图也照样进计划 */ }

                plan.Add(new PlannedPlay
                {
                    Card = copy,
                    Target = target!,
                    Cost = 0,
                    StarCost = 0,
                    Intents = intents ?? new List<AbstractIntent>(),
                });
                _copies.RemoveAt(i);
                added++;
            }
            if (added > 0)
                Log($"本回合计划追加 {added} 张「玩家杂耍复制品」（排在剧本牌之后、惊逃之前）");
        }
        catch (Exception e) { Log("追加计划失败: " + e.Message); }
    }

    private static void Fire(Task? task)
    {
        if (task == null) return;
        _ = task.ContinueWith(t => Log("异步命令异常: " + t.Exception?.GetBaseException()?.Message),
            TaskContinuationOptions.OnlyOnFaulted);
    }
}

/// <summary>玩家打出牌之后 → 走 <see cref="JugglingCopies.NotePlayerCardPlayed"/>。</summary>
[HarmonyPatch(typeof(Hook), "AfterCardPlayed")]
public static class JugglingCopyFollowPatch
{
    [HarmonyPostfix]
    public static void Postfix(CardPlay cardPlay)
    {
        try { JugglingCopies.NotePlayerCardPlayed(cardPlay); }
        catch { /* 绝不影响出牌流程 */ }
    }
}
